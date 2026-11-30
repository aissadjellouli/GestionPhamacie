namespace Pharma.Outils;

/// <summary>
/// Bascule MANUELLE sur le 2e serveur (script livré basculer-second-serveur.ps1) : CE PC devient le serveur principal. Décidée par une personne,
/// jamais lancée automatiquement. Refus si l'ancien principal répond encore (deux serveurs principaux = données incohérentes). -Essai : ne promeut rien.
/// </summary>
public sealed class BasculerSecondServeur : CommandeOutil
{
    /// <summary>Dernier message du principal reçu il y a moins de ce délai : il réplique encore (revue n° 46).</summary>
    public const int ReceptionRecenteSecondes = 60;

    /// <summary>
    /// Revue n° 46 : refus (message) si le récepteur WAL de ce PC est encore en réception (« streaming ») ou a reçu un message il y a moins de
    /// <see cref="ReceptionRecenteSecondes"/> s, ou si l'adresse du principal qu'il connaît (sender_host, sinon host de primary_conninfo, adresses
    /// IPv4 seulement) n'est pas -AncienPrincipal. Champs : statut | sender_host | secondes depuis le dernier message | primary_conninfo.
    /// </summary>
    public static string? RefusRecepteur(string ancienPrincipal, IReadOnlyList<string> champs)
    {
        string Champ(int i) => i < champs.Count ? champs[i].Trim() : "";
        if (Champ(0) == "streaming")
            return $"Ce PC reçoit encore les données du principal ({(Champ(1).Length > 0 ? Champ(1) : "adresse inconnue")}) : il est en marche. Bascule refusée : deux serveurs "
                + "principaux rendraient les données incohérentes. Arrêtez d'abord l'API et PostgreSQL du principal (ou débranchez son câble réseau).";
        if (int.TryParse(Champ(2), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var s) && s >= 0 && s < ReceptionRecenteSecondes)
            return $"Ce PC a reçu des données du principal il y a {s} s : il est sans doute encore en marche. Attendez au moins {ReceptionRecenteSecondes} s après son arrêt, puis relancez.";
        var hote = Ipv4(Champ(1)) ?? Ipv4(System.Text.RegularExpressions.Regex.Match(Champ(3), @"(?:^|\s)host\s*=\s*'?([^\s']+)").Groups[1].Value);
        if (hote is not null && hote != ancienPrincipal)
            return $"-AncienPrincipal {ancienPrincipal} n'est pas l'adresse du principal connue de ce PC ({hote}). Vérifiez l'adresse : la sonde ne vaut que pour l'adresse tapée.";
        return null;
    }

    private static string? Ipv4(string? texte) =>
        System.Net.IPAddress.TryParse(texte?.Trim(), out var ip) && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork ? ip.ToString() : null;

    public override string Nom => "basculer-second-serveur";
    public override IReadOnlyList<string> Parametres => ["AncienPrincipal", "Port", "PortApi", "PgBin", "SuperUser", "ServiceApi", "Schema", "Essai"];

    public override async Task<int> ExecuterAsync(ArgumentsOutil a, ContexteOutil c, CancellationToken ct)
    {
        var ancienPrincipal = a.Obligatoire("AncienPrincipal");
        var port = a.Entier("Port", 5432);
        var portApi = a.Entier("PortApi", 5443);
        var superUser = a.Texte("SuperUser", "postgres");
        var serviceApi = a.Texte("ServiceApi", "Tracodex API");
        var schema = a.Texte("Schema", "https");
        var essai = a.Drapeau("Essai");

        OutilsSecondServeur.ControlerIp(ancienPrincipal, $"Adresse IPv4 invalide : {ancienPrincipal}");
        if (schema is not ("http" or "https")) throw new ExceptionOutil("Schema : http ou https.");
        var mode = OutilsSecondServeur.Mode(essai);
        var pgBin = OutilsSecondServeur.PgBin(c, a.Texte("PgBin"));
        var mdpSuper = c.Saisie.DemanderSecret($"Mot de passe du superutilisateur PostgreSQL local ({superUser})");
        var psql = new PsqlSecond(c, pgBin, "localhost", port, superUser, "postgres", mdpSuper);
        Task<string> Local(string sql) => psql.ValeurAsync(sql, ct);

        // 1. Contrôles
        if (await Local("SELECT pg_is_in_recovery()") != "t") throw new ExceptionOutil("La base de ce PC n'est pas en lecture seule : ce PC est déjà le serveur principal (rien à basculer).");
        var pgRepond = await c.Plateforme.PortOuvertAsync(ancienPrincipal, port, TimeSpan.FromSeconds(3), ct);
        var apiRepond = await c.Plateforme.PortOuvertAsync(ancienPrincipal, portApi, TimeSpan.FromSeconds(3), ct);
        if (pgRepond || apiRepond)
        {
            var quoi = new List<string>();
            if (pgRepond) quoi.Add($"PostgreSQL, port {port}");
            if (apiRepond) quoi.Add($"API, port {portApi}");
            throw new ExceptionOutil($"L'ancien principal {ancienPrincipal} répond encore ({string.Join(" ; ", quoi)}). Bascule refusée : deux serveurs principaux rendraient les données " +
                "incohérentes. Sur l'ancien principal, arrêtez le service de l'API et PostgreSQL (ou débranchez son câble réseau), puis relancez.");
        }
        c.Sortie.EcrireLigne($"Ancien principal {ancienPrincipal} : ne répond plus (PostgreSQL et API).");

        // Revue n° 46 : la sonde des ports ne vaut que pour l'adresse tapée ; le récepteur WAL de CE PC dit si le vrai principal réplique encore
        // et quelle est son adresse (pg_stat_wal_receiver, sinon primary_conninfo)
        var recepteur = (await Local("SELECT COALESCE((SELECT status FROM pg_stat_wal_receiver), '') || '|' || COALESCE((SELECT sender_host FROM pg_stat_wal_receiver), '') "
            + "|| '|' || COALESCE((SELECT round(EXTRACT(EPOCH FROM now() - last_msg_receipt_time))::text FROM pg_stat_wal_receiver), '') "
            + "|| '|' || COALESCE(current_setting('primary_conninfo', true), '')")).Split('|');
        if (RefusRecepteur(ancienPrincipal, recepteur) is { } refusRecepteur) throw new ExceptionOutil(refusRecepteur);

        // 2. Dernière transaction reçue
        var derniere = await Local("SELECT COALESCE(to_char(pg_last_xact_replay_timestamp() AT TIME ZONE 'Africa/Algiers', 'DD/MM/YYYY HH24:MI:SS'), 'inconnue')");
        c.Sortie.EcrireLigne($"Dernière transaction reçue du principal : {derniere}. Ce qui a été saisi après (s'il y en a) n'est pas sur ce serveur : à ressaisir.");

        var adresses = c.Systeme.AdressesIPv4();
        if (essai)
        {
            OutilsSecondServeur.Etape(c, mode, "Promotion de la base de ce PC : SELECT pg_promote(true, 60).");
            OutilsSecondServeur.Etape(c, mode, $"Service « {serviceApi} » : démarrage automatique et relance sur erreur, redémarré (ou démarré s'il était arrêté) ; contrôle de /api/healthcheck : role = principal.");
            foreach (var ip in adresses) OutilsSecondServeur.Etape(c, mode, $"Adresse de l'API pour les postes (AdresseApiSecours) : {schema}://{ip}:{portApi}/");
            c.Sortie.EcrireLigne($"{mode} Simulation terminée : rien n'a été modifié.");
            return 0;
        }
        if (c.Saisie.DemanderTexte("Basculer : ce PC devient le serveur principal. Taper BASCULER pour confirmer") != "BASCULER")
        {
            c.Sortie.EcrireLigne("Abandon : rien n'a été modifié.");
            return 0;
        }

        // 3. Promotion
        if (await Local("SELECT pg_promote(true, 60)") != "t") throw new ExceptionOutil("Promotion non confirmée dans les 60 s : voir le journal de PostgreSQL.");
        if (await Local("SELECT pg_is_in_recovery()") != "f") throw new ExceptionOutil("La base est encore en lecture seule après la promotion.");
        c.Sortie.EcrireLigne("Base promue : ce PC est le serveur principal.");

        // 4. API : l'API en veille a déjà vu la promotion (relevé toutes les 5 s) et peut être en train de s'arrêter seule (code 10) : on attend 8 s,
        // puis on redémarre explicitement si elle tourne encore (rien d'autre ne la relancerait en principal), ou on la démarre si elle est arrêtée.
        await ServicesWindows.ConfigurerRelanceAsync(c, serviceApi, ct);
        await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(8), ct);
        var etat = await ServicesWindows.EtatAsync(c, serviceApi, ct) ?? throw new ExceptionOutil($"Service « {serviceApi} » introuvable.");
        if (etat == "Running") await ServicesWindows.RedemarrerAsync(c, serviceApi, ct);
        else if (etat == "Stopped") await ServicesWindows.DemarrerEtAttendreAsync(c, serviceApi, ct);
        var ok = false;
        string? role = null;
        for (var i = 1; i <= 20 && !ok; i++)
        {
            await c.Systeme.AttendreAsync(TimeSpan.FromSeconds(3), ct);
            role = await c.Plateforme.RoleApiAsync($"{schema}://localhost:{portApi}/api/healthcheck", TimeSpan.FromSeconds(3), ct);
            ok = role == "principal";
        }
        if (!ok) c.Avertissement($"L'API n'est pas encore principale (rôle lu : {(string.IsNullOrEmpty(role) ? "aucune réponse" : role)}) : voir le journal de l'API (section « Journaux » de son appsettings) et le message de refus éventuel. Un rôle « inconnu » = ancienne version de l'API (sans veille) : mettre à jour l'API.");
        else c.Sortie.EcrireLigne("API démarrée, joignable, rôle principal.");

        // 5. Consignes
        foreach (var ip in adresses) c.Sortie.EcrireLigne($"Postes : bouton « Basculer sur le 2e serveur » du bandeau (adresse {schema}://{ip}:{portApi}/), puis rouvrir Tracodex Officine.");
        c.Sortie.EcrireLigne("Titulaire : Administration › 2e serveur (dossiers CHIFA-Officine et MDN de ce serveur, clé identique), et CHIFA-Officine sur ce PC.");
        c.Sortie.EcrireLigne("Ancien principal : NE PAS redémarrer son API. À son retour : scripts\\second-serveur\\remettre-en-second.ps1 (il redevient 2e serveur).");
        return 0;
    }
}
