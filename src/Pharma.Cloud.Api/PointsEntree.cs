using System.Security.Cryptography.X509Certificates;
using Pharma.Cloud.Api.Reception;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared;

namespace Pharma.Cloud.Api;

/// <summary>Routes du serveur central (version 1). Erreurs en ProblemDetails ; journal sans donnée personnelle (officine, n° de lot).</summary>
public static class PointsEntree
{
    /// <summary>
    /// Refus d'activation après un code valable (lot MN2, 2026-12-10) : un seul message pour tous les cas, qui dit quoi vérifier sans dire
    /// lequel s'applique (aucune information de plus qu'avant pour qui détient un code).
    /// </summary>
    public const string RefusActivation = "Activation impossible. Vérifiez auprès de l'éditeur : code déjà utilisé, code officine déjà inscrit ailleurs ou, "
        + "pour une officine qui passe de la version légère au logiciel complet, passage non préparé ou base installée sans le code d'officine donné par l'éditeur.";

    public static void MapServeurCentral(this WebApplication app)
    {
        var v1 = app.MapGroup("/api/v1");

        // Autorité du central (certificat public seul, jamais la clé) : l'officine la lit avant d'envoyer son code d'activation et la
        // reconnaît par l'épinglage du code (EpinglageServeur.AutoriteDuCode), car Kestrel n'envoie pas la racine avec le certificat
        v1.MapGet("/autorite", (AutoriteCertification ac) => Results.Text(ac.RacinePem, "application/x-pem-file")).RequireRateLimiting("activation");

        // Activation : code à usage unique + CSR -> certificat client (3 ans) ; aucun certificat client exigé
        v1.MapPost("/activation", async (DemandeActivationDto d, AutoriteCertification ac, DepotCentral depot, TimeProvider temps,
            ILoggerFactory lf, CancellationToken ct) =>
        {
            var log = lf.CreateLogger("Pharma.Cloud.Activation");
            if (CodeActivationSync.Lire(d.Code) is not { } code || d.OfficineId == Guid.Empty)
                return Results.Problem("Code d'activation mal formé.", statusCode: 400);
            if (!ac.EmpreinteRacine.StartsWith(code.Epinglage, StringComparison.Ordinal))
                return Results.Problem("Code d'activation inconnu, expiré ou déjà utilisé.", statusCode: 403);
            var empreinteCode = CodeActivationSync.EmpreinteSecret(code.Secret);
            var valable = await depot.CodeValableAsync(empreinteCode, ct);
            if (valable is null)
            {
                await depot.JournaliserAsync(null, null, "activation_refusee", "code inconnu, expiré ou déjà utilisé", ct);
                log.LogWarning("Activation refusée : code inconnu, expiré ou déjà utilisé");
                return Results.Problem("Code d'activation inconnu, expiré ou déjà utilisé.", statusCode: 403);
            }
            if (valable.DejaActivee && valable.Officine != d.OfficineId)
            {
                await depot.JournaliserAsync(valable.Officine, null, "activation_refusee", "code officine différent", ct);
                return Results.Problem("Ce code appartient à une autre officine.", statusCode: 403);
            }
            // Lot MN2 (script central 118) : passage d'une officine légère au logiciel complet. Une base installée sans l'identifiant du
            // central est refusée AVANT toute signature de certificat ; même message que tout autre refus (aucune raison dévoilée).
            if (valable.Officine != d.OfficineId && await depot.CodePassageLegereAsync(empreinteCode, ct))
            {
                await depot.JournaliserAsync(valable.Officine, null, "legere_mise_a_niveau_refusee", "base de l'officine sans l'identifiant du central", ct);
                log.LogWarning("Activation refusée : passage d'une officine légère, identifiant de la base différent");
                return Results.Problem(RefusActivation, statusCode: 409);
            }
            X509Certificate2 cert;
            try { cert = ac.SignerDemande(d.DemandePem, d.OfficineId, valable.Serveur, temps.GetUtcNow()); }
            catch (DemandeInvalideException e)
            {
                log.LogWarning("Activation refusée : {Motif}", e.Message);
                return Results.Problem("Demande de certificat refusée.", statusCode: 400);
            }
            using (cert)
            {
                var empreinte = AutoriteCertification.Empreinte(cert);
                if (!await depot.ActiverAsync(empreinteCode, d.OfficineId, empreinte, cert.SerialNumber, cert.NotAfter.ToUniversalTime(), ct))
                    return Results.Problem(RefusActivation, statusCode: 409);
                log.LogInformation("Officine {Officine} activée (serveur {Serveur})", d.OfficineId, valable.Serveur);
                // Lot MN2 : null hors passage d'une officine légère. Le code est déjà consommé : cette lecture ne doit jamais empêcher de rendre
                // le certificat (aucune exception de la base, et pas d'annulation par le client à ce stade ; revue du 2026-12-11)
                var fiche = await depot.FicheLegerePassageAsync(d.OfficineId, CancellationToken.None);
                return Results.Ok(new ReponseActivationDto(d.OfficineId, valable.Serveur, cert.ExportCertificatePem(), ac.RacinePem,
                    new DateTimeOffset(cert.NotAfter.ToUniversalTime()), fiche));
            }
        }).RequireRateLimiting("activation");

        // Jeton court lié au certificat présenté
        v1.MapPost("/jeton", async (HttpContext ctx, JetonsCentral jetons, CancellationToken ct) =>
        {
            var (etat, refus) = await CertificatAsync(ctx, ct);
            if (etat is null) return refus!;
            var (jeton, expire) = jetons.Emettre(etat.Value.Etat.Officine, etat.Value.Etat.Serveur, etat.Value.Empreinte, ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
            return Results.Ok(new ReponseJetonDto(jeton, expire));
        }).RequireRateLimiting("officine");

        // Dépôt d'un lot sync-v1 (corps = lot sérialisé) ; accusé
        v1.MapPost("/lots", async (HttpContext ctx, DepotCentral depot, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            var log = lf.CreateLogger("Pharma.Cloud.Lots");
            byte[] contenu;
            try { contenu = await LireCorpsAsync(ctx.Request, ct); }
            catch (CorpsTropGrosException)
            {
                log.LogWarning("Lot refusé pour l'officine {Officine} : corps annoncé plus grand que {Max} octets", appelant.Officine, ControleLot.TailleMax);
                return Results.Problem(ControleLot.MessageClient(StatusCodes.Status413PayloadTooLarge), statusCode: StatusCodes.Status413PayloadTooLarge);
            }
            var c = ControleLot.Controler(contenu, appelant.Officine);
            if (!c.Valide)
            {
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "lot_refuse", c.Refus, ct);
                log.LogWarning("Lot refusé pour l'officine {Officine} : {Motif}", appelant.Officine, c.Refus);
                return Results.Problem(ControleLot.MessageClient(c.CodeHttp), statusCode: c.CodeHttp);
            }
            var e = c.Lot!.EnTete;
            try
            {
                var (statut, dernier) = await depot.DeposerAsync(appelant.Officine, e.Epoque, e.NumeroLot, e.Empreinte, e.VersionContrat, contenu, ct);
                if (statut is StatutsLot.EmpreinteDifferente)
                {
                    await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "lot_anomalie", $"lot {e.Epoque}/{e.NumeroLot} : empreinte différente", ct);
                    log.LogWarning("Officine {Officine} : lot {Epoque}/{Numero} déjà reçu avec une autre empreinte", appelant.Officine, e.Epoque, e.NumeroLot);
                    // Accusé JSON (et non ProblemDetails) : l'officine lit le dernier lot reçu et détecte un retour en arrière (revue du 2026-11-22)
                    return AccuseConflit(new AccuseLotDto(e.Epoque, e.NumeroLot, statut, dernier));
                }
                if (statut is "quota_depasse")
                {
                    await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "quota_depasse", $"lot {e.Epoque}/{e.NumeroLot}", ct);
                    log.LogWarning("Officine {Officine} : quota journalier atteint (lot {Epoque}/{Numero})", appelant.Officine, e.Epoque, e.NumeroLot);
                    return Results.Problem("Quota journalier de l'officine atteint : nouvel essai plus tard.", statusCode: StatusCodes.Status429TooManyRequests);
                }
                // Voie descendante : l'accusé porte les éléments plus récents que la version donnée par l'officine (en-tête facultatif)
                ChangementsDescendantsDto? desc = null;
                if (long.TryParse(ctx.Request.Headers[ChangementsDescendantsDto.EnTeteVersion].ToString(), System.Globalization.NumberStyles.None,
                        System.Globalization.CultureInfo.InvariantCulture, out var vd))
                    desc = await depot.DescendantsAsync(appelant.Officine, vd, ct);
                if (statut is StatutsLot.Trou)
                    return AccuseConflit(new AccuseLotDto(e.Epoque, e.NumeroLot, statut, dernier, desc));
                // Accord, retrait, fiche ou horaires de la vitrine : la publication refait l'image tout de suite (anti-rebond dans le moteur)
                if (statut is StatutsLot.Accepte && Vitrine.SignalPublicationVitrine.Concerne(c.Lot!.Lignes.Select(l => l.Table)))
                    ctx.RequestServices.GetService<Vitrine.SignalPublicationVitrine>()?.Demander();
                log.LogInformation("Officine {Officine} : lot {Epoque}/{Numero} {Statut} ({Lignes} lignes)", appelant.Officine, e.Epoque, e.NumeroLot, statut, e.NombreLignes);
                return Results.Ok(new AccuseLotDto(e.Epoque, e.NumeroLot, statut, dernier, desc));
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "P0001" || p.SqlState.StartsWith("22", StringComparison.Ordinal) || p.SqlState.StartsWith("23", StringComparison.Ordinal))
            {
                // Détail technique sans valeur de donnée : code SQL, table, colonne, contrainte (jamais le texte d'erreur, qui peut citer une valeur)
                var detail = $"lot {e.Epoque}/{e.NumeroLot} : SQL {p.SqlState} {p.TableName} {p.ColumnName} {p.ConstraintName}".TrimEnd();
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "lot_refuse", detail, ct);
                log.LogWarning("Officine {Officine} : {Detail}", appelant.Officine, detail);
                return Results.Problem("Lot refusé : contenu incompatible avec la base centrale (détail au journal du serveur central).", statusCode: 422);
            }
            catch (ReponseCentraleVideException v)
            {
                // Anomalie de la base centrale (aucune ligne rendue) : notée, et passagère pour l'officine (503 : elle réessaie)
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "lot_refuse", $"lot {e.Epoque}/{e.NumeroLot} : réponse vide de {v.Fonction}", ct);
                log.LogError("Officine {Officine} : lot {Epoque}/{Numero}, aucune ligne rendue par {Fonction}", appelant.Officine, e.Epoque, e.NumeroLot, v.Fonction);
                return Results.Problem("Serveur central momentanément indisponible : nouvel essai au prochain passage.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        }).RequireRateLimiting("lots");

        // Dernier lot reçu d'une époque (reprise) et plus grande époque reçue de l'officine (champ facultatif, 2026-11-18)
        v1.MapGet("/etat", async (int epoque, HttpContext ctx, DepotCentral depot, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            var (dernier, epoqueMax) = await depot.EtatAsync(appelant.Officine, epoque, ct);
            return Results.Ok(new EtatCentralDto(epoque, dernier, epoqueMax));
        }).RequireRateLimiting("officine");

        // Lot S6.1 (script 020) : plus grand id reçu par table, réservé à l'officine appelante (avance des séquences après une restauration)
        v1.MapGet("/maximums", async (HttpContext ctx, DepotCentral depot, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            return Results.Ok(new MaximumsCentralDto(await depot.MaximumsAsync(appelant.Officine, ct)));
        }).RequireRateLimiting("officine");

        // Lot S6.5.3 (script 022) : déclaration d'un changement d'époque (« Repartir sur une nouvelle époque »), avant tout lot de la
        // nouvelle époque. Renvoi identique : 200 avec la déclaration existante ; autre contenu pour la même époque : 409 ; refus : 400.
        v1.MapPost("/epoque", async (DeclarationEpoqueDto d, HttpContext ctx, DepotCentral depot, ILoggerFactory journaux, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            if (d.Refus() is { } motif) return Results.Problem(motif, statusCode: 400);
            var log = journaux.CreateLogger("Pharma.Cloud.Epoque");
            try
            {
                var rep = await depot.DeclarerEpoqueAsync(appelant.Officine, d, ct);
                log.LogInformation("Officine {Officine} : époque {Ancienne} -> {Nouvelle} déclarée (déjà reçue : {Deja}, avant le premier lot : {Avant})",
                    appelant.Officine, d.AncienneEpoque, d.NouvelleEpoque, rep.DejaDeclaree, rep.AvantPremierLot);
                return Results.Ok(rep);
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "23505")
            {
                return Results.Problem("Une autre déclaration de cette époque a déjà été reçue : la première fait foi.", statusCode: 409);
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "22023")
            {
                // Raison écrite au journal du central (époques, n° de lot ou fin de chaîne : aucune donnée de patient)
                log.LogWarning("Officine {Officine} : déclaration d'époque {Nouvelle} refusée : {Raison}", appelant.Officine, d.NouvelleEpoque, p.MessageText);
                return Results.Problem("Déclaration refusée par le serveur central (époques, n° de lot ou fins de chaîne).", statusCode: 400);
            }
        }).RequireRateLimiting("officine");

        // Voie descendante (script 005) : échange léger initié par l'officine à chaque passage, même sans lot à envoyer
        v1.MapPost("/echange", async (EchangeDescendantDto d, HttpContext ctx, DepotCentral depot, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            if (d.VersionAppliquee < 0) return Results.Problem("Version descendante hors bornes.", statusCode: 400);
            return Results.Ok(await depot.DescendantsAsync(appelant.Officine, d.VersionAppliquee, ct));
        }).RequireRateLimiting("officine");

        // Lot S7.2b (script 033) : code de rattachement demandé par le poste (Administration › Synchronisation › Accès à distance).
        // Officine = celle du certificat et du jeton (AppelantAsync), jamais un champ de la demande ; code montré une seule fois
        // (réponse non mise en cache), jamais journalisé ; compte inconnu, non titulaire ou désactivé : même réponse neutre (422) ;
        // 5 demandes par heure et par officine (429 avec motif).
        v1.MapPost("/rattachement", async (DemandeCodeRattachementDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            var log = lf.CreateLogger("Pharma.Cloud.Rattachement");
            try
            {
                var (statut, code, expire) = await Comptes.RattachementPoste.DemanderAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d.Compte, ct);
                if (Comptes.RattachementPoste.Reponse(statut) is { } r)
                {
                    log.LogWarning("Officine {Officine} : code de rattachement non délivré ({Statut})", appelant.Officine, statut);
                    return Results.Problem(r.Motif, statusCode: r.Code);
                }
                log.LogInformation("Officine {Officine} : code de rattachement délivré au poste (30 min)", appelant.Officine);
                return Results.Ok(new ReponseCodeRattachementDto(code!, expire!.Value));
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501")
            {
                // Certificat révoqué ou officine partie entre le contrôle de l'API et la base
                return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401);
            }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Script 138 : 3e copie de la clé de restauration des sauvegardes (fichier chiffré par le mot de passe et le code de secours du titulaire,
        // illisible ici). Officine = celle du certificat et du jeton, jamais un champ de la demande ; contenu jamais journalisé.
        v1.MapPost("/cle-restauration", async (DepotCleRestaurationDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            if (Sauvegardes.CleRestaurationPoste.Lire(d) is not { } depot) return Results.Problem("Copie de clé de restauration mal formée.", statusCode: 422);
            try
            {
                var statut = await Sauvegardes.CleRestaurationPoste.DeposerAsync(db, appelant.Officine, appelant.EmpreinteCertificat, depot.Empreinte, depot.Fichier, ct);
                lf.CreateLogger("Pharma.Cloud.CleRestauration").LogInformation("Officine {Officine} : copie de clé de restauration {Statut} (empreinte {Empreinte})",
                    appelant.Officine, statut, depot.Empreinte[..16]);
                return Results.Ok(new { statut });
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "22023") { return Results.Problem("Copie de clé de restauration refusée (format ou nombre de copies).", statusCode: 422); }
        }).RequireRateLimiting("officine");

        v1.MapGet("/cle-restauration", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Sauvegardes.CleRestaurationPoste.LireAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        // Lot S7.3 (script 034) : comptes distants rattachés à l'officine du certificat, droits (dont « ordres »), retrait (effet
        // immédiat, ordres ouverts du compte annulés). Officine = celle du certificat et du jeton, jamais un champ de la demande ; le
        // mot de passe du titulaire est vérifié par l'API locale avant l'appel.
        v1.MapGet("/acces-distants", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Comptes.AccesDistantsPoste.ListerAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Lot RS2 (script 046) : stock du groupe du titulaire. Officine = celle du certificat et du jeton, jamais un champ de la demande ;
        // règles (groupe, réciprocité, restrictions, limites) et journal des consultations dans la base ; aucun nom de patient, aucun prix.
        v1.MapPost("/reseau/groupe", async (DemandeReseauGroupeDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.RechercherGroupeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        // Lot RS4 (script 062), DÉSACTIVÉ par l'interrupteur de l'éditeur tant que les conditions R1 à R5 ne sont pas levées : recherche dans un
        // réseau par défaut ou d'entraide de l'officine du certificat (réponse oui/non) ; état de l'interrupteur et réseaux de recherche.
        // Interrupteur faux : statut « indisponible_rs4 », aucune donnée lue ni journalisée. Jamais de prix, de fournisseur ni de quantité réelle.
        v1.MapPost("/reseau/zone", async (DemandeReseauZoneDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.RechercherZoneAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        // « Go cascade » (script 067) : recherche en cascade dans tous les réseaux de l'officine du certificat (groupe toujours ; hors groupe
        // seulement si l'interrupteur de l'éditeur est vrai). Officine = celle du certificat, jamais un champ de la demande.
        v1.MapPost("/reseau/cascade", async (DemandeReseauCascadeDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.RechercherCascadeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        v1.MapGet("/reseau/zone/etat", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.EtatZoneAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Script central 060 (décision M3) : confirmation, depuis le poste, de l'appartenance au groupe du titulaire. Officine = celle du
        // certificat et du jeton, jamais un champ de la demande ; la base journalise la confirmation (journal de l'officine).
        v1.MapGet("/reseau/groupe/confirmation", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.EtatGroupeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Script central 061 : « Mes réseaux » du poste (lecture seule). Officine = celle du certificat et du jeton ; aucun nom de membre rendu.
        v1.MapGet("/reseau/mes-reseaux", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.MesReseauxAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Script central 066 : l'officine quitte un réseau (par défaut ou d'entraide) depuis le poste. Officine = celle du certificat et du jeton, jamais un
        // champ de la demande ; le poste a vérifié le droit « reseau.regler » et le mot de passe de l'employé ; les règles et le journal (action venue du
        // poste, numéro d'employé seulement) sont dans la base. Aucune donnée de patient ni de stock.
        v1.MapPost("/reseau/quitter", async (DemandeQuitterReseauCentralDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try
            {
                var r = await Reseau.ReseauPoste.QuitterAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d, ct);
                lf.CreateLogger("Pharma.Cloud.Reseau").LogInformation("Officine {Officine} : départ d'un réseau depuis le poste, statut {Statut}", appelant.Officine, r.Statut);
                return Results.Ok(r);
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Script central 063 (lot RSG) : pharmacies de garde du jour de la zone de l'officine et gardes à venir de l'officine (lecture seule).
        // Officine = celle du certificat et du jeton ; informations publiques seulement ; ouvert à toute officine inscrite (décision Q14).
        v1.MapGet("/gardes", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.GardesPoste.EtatAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        // Tracodex Qarib (lot C2, scripts centraux 080 et 082) : état de publication de l'officine et texte de la charte, en lecture seule.
        // Officine = celle du certificat et du jeton ; ouvert à toute officine inscrite (aucun pack, décision Q19). L'accord, les horaires et la
        // fiche publique voyagent par la synchronisation montante existante : aucune route d'écriture.
        v1.MapGet("/vitrine/etat", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Vitrine.VitrinePoste.EtatAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        v1.MapGet("/vitrine/charte", async (string? langue, HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try
            {
                return await Vitrine.VitrinePoste.CharteAsync(db, appelant.Officine, appelant.EmpreinteCertificat, langue, ct) is { } charte
                    ? Results.Ok(charte)
                    : Results.Problem("Aucune version de la charte n'est publiée.", statusCode: 404);
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        // Tracodex Qarib « ordonnance et réservation » (lot C5, scripts centraux 091 à 093) : routes du poste sous /api/v1/patients (certificat et jeton de l'officine)
        Patients.PatientsRoutes.Mapper(v1, AppelantAsync);

        // Service matériel, lot 5 (script central 108) : écran « Matériel et service » du poste sous /api/v1/materiel (certificat et jeton de l'officine)
        Materiel.MaterielRoutes.Mapper(v1, AppelantAsync);
        Confreres.ConfreresRoutes.Mapper(v1, AppelantAsync);   // lot 2c, script central 109 : demandes entre officines du groupe

        v1.MapPost("/reseau/groupe/confirmation", async (DemandeConfirmationGroupeDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try
            {
                var r = await Reseau.ReseauPoste.ConfirmerGroupeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d.Confirme, ct);
                lf.CreateLogger("Pharma.Cloud.Reseau").LogInformation("Officine {Officine} : confirmation du groupe du titulaire {Etat} depuis le poste",
                    appelant.Officine, d.Confirme ? "donnée" : "retirée");
                return Results.Ok(r);
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Lot RS3d (script 051) : empreintes des référentiels géographiques de l'officine (données publiques) ; écarts calculés par la base.
        // Corps JSON lu tel quel (format empreintes-v1 contrôlé par la base), borné en taille.
        v1.MapPost("/referentiels/empreintes", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            if (ctx.Request.ContentLength is > Referentiels.ReferentielsPoste.OctetsMax) return Results.Problem("Empreintes trop volumineuses.", statusCode: 413);
            // Lecture en flux, bornée : refus dès que la limite est dépassée, aucun tampon de la taille maximale
            if (await Referentiels.ReferentielsPoste.LireCorpsAsync(ctx.Request.Body, ct) is not { } corps) return Results.Problem("Empreintes trop volumineuses.", statusCode: 413);
            try { System.Text.Json.JsonDocument.Parse(corps).Dispose(); }
            catch (System.Text.Json.JsonException) { return Results.Ok(new ReponseEmpreintesReferentielsDto("format", 0)); }
            try { return Results.Ok(await Referentiels.ReferentielsPoste.EmpreintesAsync(db, appelant.Officine, appelant.EmpreinteCertificat, corps, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        // « Go stock réseau » (script 130) : liste du stock d'une officine du groupe du titulaire qui l'a ouverte ; jamais hors groupe. Officine qui
        // consulte = celle du certificat ; règles, filtre, pagination et journal des pages vues dans la base. Jamais de prix, fournisseur, vente,
        // patient ni médecin.
        v1.MapGet("/reseau/groupe/stock/officines", async (HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.OfficinesStockGroupeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        v1.MapPost("/reseau/groupe/stock", async (DemandeStockGroupeDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.StockGroupeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        v1.MapGet("/reseau/groupe/stock/vues", async (int? page, int? taille, HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.VuesStockGroupeAsync(db, appelant.Officine, appelant.EmpreinteCertificat, page ?? 1, taille ?? 20, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        v1.MapGet("/reseau/consultations", async (int? page, int? taille, HttpContext ctx, Npgsql.NpgsqlDataSource db, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            ctx.Response.Headers.CacheControl = "no-store";
            try { return Results.Ok(await Reseau.ReseauPoste.ConsultationsAsync(db, appelant.Officine, appelant.EmpreinteCertificat, page ?? 1, taille ?? 20, ct)); }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
        }).RequireRateLimiting("officine");

        v1.MapPost("/acces-distants/droits", async (DemandeDroitsCompteDistantDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            try
            {
                var (statut, annules) = await Comptes.AccesDistantsPoste.DroitsAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d.Compte, d.Droits, ct);
                if (Comptes.AccesDistantsPoste.Reponse(statut) is { } r) return Results.Problem(r.Motif, statusCode: r.Code);
                lf.CreateLogger("Pharma.Cloud.AccesDistants").LogInformation("Officine {Officine} : droits d'un compte distant changés par le poste ({Annules} ordre(s) annulé(s))",
                    appelant.Officine, annules);
                return Results.Ok(new ReponseCompteDistantDto(annules));
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        v1.MapPost("/acces-distants/retrait", async (DemandeRetraitCompteDistantDto d, HttpContext ctx, Npgsql.NpgsqlDataSource db, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            try
            {
                var (statut, annules) = await Comptes.AccesDistantsPoste.RetirerAsync(db, appelant.Officine, appelant.EmpreinteCertificat, d.Compte, ct);
                if (Comptes.AccesDistantsPoste.Reponse(statut) is { } r) return Results.Problem(r.Motif, statusCode: r.Code);
                lf.CreateLogger("Pharma.Cloud.AccesDistants").LogInformation("Officine {Officine} : compte distant retiré par le poste ({Annules} ordre(s) annulé(s))",
                    appelant.Officine, annules);
                return Results.Ok(new ReponseCompteDistantDto(annules));
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "42501") { return Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401); }
            catch (ReponseCentraleVideException v) { return AnomalieBase(lf, appelant.Officine, v); }
        }).RequireRateLimiting("officine");

        // Lot S5.3 : téléchargement d'un fichier de référentiel (nomenclature) désigné par un ordre de cette officine ; 404 sinon
        v1.MapGet("/referentiels/{id:long}", async (long id, HttpContext ctx, DepotCentral depot, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            var contenu = await depot.ReferentielAsync(appelant.Officine, id, ct);
            if (contenu is null)
            {
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "referentiel_refuse", $"fichier {id}", ct);
                return Results.Problem("Fichier inconnu ou non destiné à cette officine.", statusCode: 404);
            }
            await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "referentiel_telecharge", $"fichier {id}", ct);
            return Results.Bytes(contenu, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        }).RequireRateLimiting("officine");

        // Lot S6 : début d'un chargement complet (avant le premier lot qui contient ses lignes « instantane »)
        v1.MapPost("/chargement/debut", async (DebutChargementDto d, HttpContext ctx, DepotCentral depot, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            if (d.Refus() is { } motif) return Results.Problem(motif, statusCode: 400);
            var log = lf.CreateLogger("Pharma.Cloud.Chargement");
            try
            {
                var (dernier, abandonnes) = await depot.DebuterChargementAsync(appelant.Officine, d, ct);
                ctx.RequestServices.GetRequiredService<SuiviChargementCentral>().Oublier(appelant.EmpreinteCertificat);
                log.LogInformation("Officine {Officine} : début du chargement {Numero} ({Motif}, {Tables} tables, {Abandonnes} lot(s) abandonné(s))",
                    appelant.Officine, d.Numero, d.Motif, d.Tables.Count, abandonnes);
                return Results.Ok(new ReponseDebutChargementDto(d.Numero, dernier, abandonnes));
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "P0001" && p.MessageText.StartsWith("quota_depasse", StringComparison.Ordinal))
            {
                // Trop de chargements complets sur 24 h (script 009) : refus temporaire, l'officine réessaiera plus tard
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "quota_depasse", $"début du chargement {d.Numero}", ct);
                log.LogWarning("Officine {Officine} : début du chargement {Numero} refusé (quota de chargements sur 24 h)", appelant.Officine, d.Numero);
                return Results.Problem("Trop de chargements complets sur 24 heures : réessayez plus tard.", statusCode: 429);
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "P0001")
            {
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "chargement_refuse", $"début du chargement {d.Numero} : SQL {p.SqlState}", ct);
                log.LogWarning("Officine {Officine} : début du chargement {Numero} refusé", appelant.Officine, d.Numero);
                return Results.Problem("Chargement refusé (détail au journal du serveur central).", statusCode: 422);
            }
        }).RequireRateLimiting("officine");

        // Lot S6 : fin d'un chargement complet (toutes ses lignes accusées) ; lignes absentes de l'officine signalées et gardées
        v1.MapPost("/chargement/fin", async (FinChargementDto d, HttpContext ctx, DepotCentral depot, ILoggerFactory lf, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            if (d.Numero < 1 || d.Lignes is null || d.Lignes.Count > 300 || d.Lignes.Values.Any(v => v < 0))
                return Results.Problem("Fin de chargement mal formée.", statusCode: 400);
            var log = lf.CreateLogger("Pharma.Cloud.Chargement");
            try
            {
                var (absentes, parTable, vues) = await depot.TerminerChargementAsync(appelant.Officine, d.Numero,
                    System.Text.Json.JsonSerializer.Serialize(d.Lignes), ct);
                ctx.RequestServices.GetRequiredService<SuiviChargementCentral>().Oublier(appelant.EmpreinteCertificat);
                if (absentes > 0)
                    log.LogWarning("Officine {Officine} : chargement {Numero} terminé, {Absentes} ligne(s) absente(s) de l'officine signalée(s) et gardée(s)",
                        appelant.Officine, d.Numero, absentes);
                else log.LogInformation("Officine {Officine} : chargement {Numero} terminé", appelant.Officine, d.Numero);
                return Results.Ok(new ReponseFinChargementDto(d.Numero, absentes,
                    System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long>>(parTable) ?? [],
                    System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, long>>(vues) ?? []));
            }
            catch (Npgsql.PostgresException p) when (p.SqlState == "P0001")
            {
                await depot.JournaliserAsync(appelant.Officine, appelant.EmpreinteCertificat, "chargement_refuse", $"fin du chargement {d.Numero} : SQL {p.SqlState}", ct);
                log.LogWarning("Officine {Officine} : fin du chargement {Numero} refusée", appelant.Officine, d.Numero);
                return Results.Problem("Fin de chargement refusée (chargement inconnu ou remplacé).", statusCode: 422);
            }
        }).RequireRateLimiting("officine");

        // Renouvellement avant l'échéance : nouveau certificat (nouvelle clé), l'ancien reste valable jusqu'à son échéance
        v1.MapPost("/certificat/renouveler", async (DemandeRenouvellementDto d, HttpContext ctx, AutoriteCertification ac, DepotCentral depot,
            TimeProvider temps, CancellationToken ct) =>
        {
            var (appelant, refus) = await AppelantAsync(ctx, ct);
            if (appelant is null) return refus!;
            X509Certificate2 cert;
            try { cert = ac.SignerDemande(d.DemandePem, appelant.Officine, appelant.Serveur, temps.GetUtcNow()); }
            catch (DemandeInvalideException) { return Results.Problem("Demande de certificat refusée.", statusCode: 400); }
            using (cert)
            {
                if (!await depot.RenouvelerAsync(appelant.EmpreinteCertificat, AutoriteCertification.Empreinte(cert), cert.SerialNumber, cert.NotAfter.ToUniversalTime(), ct))
                    return Results.Problem("Renouvellement refusé.", statusCode: 403);
                return Results.Ok(new ReponseActivationDto(appelant.Officine, appelant.Serveur, cert.ExportCertificatePem(), ac.RacinePem,
                    new DateTimeOffset(cert.NotAfter.ToUniversalTime())));
            }
        }).RequireRateLimiting("renouvellement");
    }

    /// <summary>
    /// Une fonction SQL du central n'a rendu aucune ligne (cloisonnement, fonction modifiée) : 503 passager, noté au journal applicatif
    /// (nom de la fonction, jamais de donnée).
    /// </summary>
    private static IResult AnomalieBase(ILoggerFactory lf, Guid officine, ReponseCentraleVideException v)
    {
        lf.CreateLogger("Pharma.Cloud.Comptes").LogError("Officine {Officine} : aucune ligne rendue par {Fonction}", officine, v.Fonction);
        return Results.Problem("Serveur central momentanément indisponible : nouvel essai plus tard.", statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    /// <summary>
    /// Corps d'un dépôt de lot lu UNE fois (revue du 2026-11-22 : il était copié deux fois, jusqu'à 17 Mio) : tableau de la taille annoncée
    /// (Content-Length), sinon flux en mémoire ; la taille maximale reste celle du serveur. Un corps plus court que l'annonce : erreur.
    /// </summary>
    public static async Task<byte[]> LireCorpsAsync(HttpRequest requete, CancellationToken ct, long maximum = ControleLot.TailleMax)
    {
        // Refus AVANT toute allocation : un Content-Length annoncé plus grand que la taille maximale ne réserve rien
        if (requete.ContentLength is long annonce && annonce > maximum) throw new CorpsTropGrosException();
        if (requete.ContentLength is long n && n >= 0 && n <= Array.MaxLength)
        {
            var contenu = new byte[n];
            await requete.Body.ReadExactlyAsync(contenu, ct);
            return contenu;
        }
        using var flux = new MemoryStream();
        await requete.Body.CopyToAsync(flux, ct);
        return flux.ToArray();
    }

    /// <summary>Corps annoncé (Content-Length) plus grand que la taille maximale : refusé en 413 sans allocation.</summary>
    public sealed class CorpsTropGrosException : Exception;

    /// <summary>
    /// Refus 409 d'un dépôt de lot avec son accusé en JSON (trou, lot déjà reçu avec un autre contenu), lu côté officine par
    /// <see cref="AccuseConflitLot.LireAsync"/>.
    /// </summary>
    public static IResult AccuseConflit(AccuseLotDto accuse) =>
        Results.Json(accuse, statusCode: StatusCodes.Status409Conflict, contentType: AccuseConflitLot.TypeJson);

    /// <summary>Certificat client émis par l'autorité, connu, ni révoqué ni échu, officine non résiliée.</summary>
    private static async Task<((EtatCertificat Etat, string Empreinte)?, IResult?)> CertificatAsync(HttpContext ctx, CancellationToken ct)
    {
        var c = ctx.Connection.ClientCertificate ?? await ctx.Connection.GetClientCertificateAsync(ct);
        if (c is null) return (null, Results.Problem("Certificat client exigé.", statusCode: 401));
        var temps = ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        // Chaîne déjà vérifiée par le middleware pour CE certificat (revue du 2026-11-22) : pas une 2e construction de X509Chain
        var dejaVerifie = ctx.Items[Program.CertificatVerifie] is X509Certificate2 v && ReferenceEquals(v, c);
        if (!dejaVerifie && !ctx.RequestServices.GetRequiredService<AutoriteCertification>().ValiderClient(c, temps))
            return (null, Results.Problem("Certificat client non reconnu.", statusCode: 401));
        var empreinte = AutoriteCertification.Empreinte(c);
        var depot = ctx.RequestServices.GetRequiredService<DepotCentral>();
        var etat = await depot.CertificatAsync(empreinte, ct);
        if (etat is null || etat.Revoque || etat.Resiliee || etat.Echeance <= temps)
        {
            await depot.JournaliserAsync(etat?.Officine, empreinte, "certificat_refuse", etat is null ? "inconnu" : etat.Revoque ? "révoqué" : etat.Resiliee ? "officine résiliée" : "échu", ct);
            return (null, Results.Problem("Certificat révoqué, échu ou inconnu.", statusCode: 401));
        }
        return ((etat, empreinte), null);
    }

    /// <summary>Jeton valide, lié au certificat présenté, et certificat toujours valable (révocation consultée à chaque appel).</summary>
    private static async Task<(AppelantSync?, IResult?)> AppelantAsync(HttpContext ctx, CancellationToken ct)
    {
        var (etat, refus) = await CertificatAsync(ctx, ct);
        if (etat is null) return (null, refus);
        var entete = ctx.Request.Headers.Authorization.ToString();
        if (!entete.StartsWith("Bearer ", StringComparison.Ordinal)) return (null, Results.Problem("Jeton d'accès exigé.", statusCode: 401));
        var appelant = await ctx.RequestServices.GetRequiredService<JetonsCentral>()
            .VerifierAsync(entete["Bearer ".Length..], etat.Value.Empreinte, ctx.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow());
        if (appelant is null || appelant.Officine != etat.Value.Etat.Officine)
            return (null, Results.Problem("Jeton invalide, expiré ou non lié à ce certificat.", statusCode: 401));
        return (appelant, null);
    }
}
