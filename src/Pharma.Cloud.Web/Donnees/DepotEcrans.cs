using Npgsql;
using NpgsqlTypes;
using Pharma.Cloud.Web.Codes;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>Session distante lue en base (jamais le jeton : seulement son empreinte circule vers la base).</summary>
public sealed record SessionEcran(long Id, Guid Compte, string Identifiant, string Nom, string Role, string Etape, DateTime ExpireLe, bool Provisoire)
{
    public bool Ouverte => Etape == "ouverte";
    public bool Editeur => Role == "editeur";
    public bool Titulaire => Role == "titulaire";
    /// <summary>Script central 106 : technicien, limité aux interventions que l'éditeur lui affecte.</summary>
    public bool Technicien => Role == "technicien";
}

/// <summary>Résultat tabulaire d'une fonction cloud_ecran_* : noms de colonnes (ceux de la base) et valeurs.</summary>
public sealed record TableEcran(IReadOnlyList<string> Colonnes, IReadOnlyList<object?[]> Lignes, long Total)
{
    public static readonly TableEcran Vide = new([], [], 0);

    public object? Valeur(object?[] ligne, string colonne) => Colonnes.ToList().IndexOf(colonne) is >= 0 and var i ? ligne[i] : null;
}

/// <summary>
/// Accès à la base centrale pour les écrans : connexion rattachée au rôle pharma_cloud_ecrans (script central 030), qui n'a AUCUN
/// droit sur les tables ; seulement des appels paramétrés aux fonctions cloud_ecran_* (noms fixés dans ce fichier, jamais saisis).
/// Pour une officine, cloud_ecran_ouvrir (droit vérifié par la base) puis la lecture, dans la même transaction.
/// </summary>
public sealed class DepotEcrans(NpgsqlDataSource db)
{
    public const string Controle = """
        SELECT r.rolname::text, r.rolsuper, r.rolbypassrls, pg_has_role(current_user, 'pharma_cloud_ecrans', 'MEMBER'),
               EXISTS (SELECT 1 FROM pg_tables t WHERE t.schemaname = 'public' AND t.tableowner = current_user)
        FROM pg_roles r WHERE r.rolname = current_user
        """;

    /// <summary>Refuse une connexion trop puissante (superutilisateur, BYPASSRLS, propriétaire) ou non rattachée au rôle des écrans.</summary>
    public async Task<string> ControlerRoleAsync(CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(Controle);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("Rôle de connexion introuvable.");
        var (role, super, contourne, membre, proprietaire) = (r.GetString(0), r.GetBoolean(1), r.GetBoolean(2), r.GetBoolean(3), r.GetBoolean(4));
        if (super || contourne || proprietaire || !membre)
            throw new InvalidOperationException(
                $"Connexion refusée pour les écrans : le rôle {role} doit être membre de pharma_cloud_ecrans, ni superutilisateur, ni BYPASSRLS, ni propriétaire d'une table.");
        return role;
    }

    // ------------------------------------------------------------------ connexion et session
    public async Task<(Guid? Compte, string? Empreinte)> DebutConnexionAsync(string identifiant, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT compte_id, empreinte_mot_de_passe FROM cloud_ecran_debut_connexion($1)", identifiant);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetGuid(0), r.IsDBNull(1) ? null : r.GetString(1)) : (null, null);
    }

    public async Task<string> FinConnexionAsync(Guid? compte, bool reussi, string? empreinteJeton, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_fin_connexion($1, $2, $3)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)compte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.AddWithValue(reussi);
        cmd.Parameters.Add(Texte(empreinteJeton));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<SessionEcran?> SessionAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT session_id, compte_id, identifiant, nom, role, etape, expire_le, mot_de_passe_provisoire FROM cloud_ecran_session($1)", empreinteJeton);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new SessionEcran(r.GetInt64(0), r.GetGuid(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetDateTime(6), r.GetBoolean(7))
            : null;
    }

    /// <summary>Nouveau code (script central 037 : canal fichier, email, sms ou les_deux) ; contact rendu pour l'envoi seulement.</summary>
    public async Task<(string Statut, DestinataireCode? Destinataire)> CreerCodeAsync(string empreinteJeton, string objet, string empreinteCode, string canal, string? action, CancellationToken ct)
    {
        // Script central 065 : l'action de la demande est notée en clair avec le code (statut « autre_action » au contrôle) ; null pour la connexion
        await using var cmd = Commande("SELECT statut, identifiant, email, telephone FROM cloud_ecran_code_avec_action($1, $2, $3, $4, $5)", empreinteJeton, objet, empreinteCode, canal, action);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        var statut = r.GetString(0);
        return statut == "envoye"
            ? (statut, new DestinataireCode(r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3)))
            : (statut, null);
    }

    public async Task<(string Statut, string? Etape)> ValiderCodeConnexionAsync(string empreinteJeton, string? empreinteCode, string nouvelleEmpreinte, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, etape FROM cloud_ecran_valider_code_connexion($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(Texte(nouvelleEmpreinte));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1));
    }

    public async Task<string> ChangerMotDePasseAsync(string empreinteJeton, string empreinteBcrypt, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut FROM cloud_ecran_changer_mot_de_passe($1, $2)", empreinteJeton, empreinteBcrypt);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task DeconnexionAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT cloud_ecran_deconnexion($1)", empreinteJeton);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Script central 042 : déconnexion avec le motif demandé par la page (« inactivite » retenu seulement si la base constate
    /// l'inactivité) ; base sans le 042 (fonction absente) : déconnexion ordinaire, jamais d'erreur pour l'utilisateur.
    /// </summary>
    public async Task DeconnexionAsync(string empreinteJeton, string? motif, CancellationToken ct)
    {
        try
        {
            await using var cmd = Commande("SELECT cloud_ecran_deconnexion($1, $2)", empreinteJeton, motif);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UndefinedFunction)
        {
            await DeconnexionAsync(empreinteJeton, ct);
        }
    }

    // ------------------------------------------------------------------ lecture
    public Task<TableEcran> OfficinesAsync(string empreinteJeton, string? texte, string etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_officines($1, $2, $3, $4, $5)", [Texte(empreinteJeton), Texte(texte), Texte(etat), Entier(page), Entier(taille)], ct);

    // Script central 089 : filtres facultatifs (période à l'heure d'Algérie, résultat) ; sans filtre, même liste qu'avant.
    // Script central 139 (carnet des opérations, loi 25-11) : motif de chaque ligne et motif saisi ; la lecture est tracée par la base.
    public Task<TableEcran> MonJournalAsync(string empreinteJeton, int page, int taille, CancellationToken ct, FiltreListe? filtre = null) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_mon_journal_motif($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Date(filtre?.Du), Date(filtre?.Au), Texte(filtre?.Resultat), Entier(page), Entier(taille)], ct);

    /// <summary>Lecture d'une rubrique de la fiche (fonction de la liste fixe Rubriques) ; null si l'ouverture est refusée par la base.</summary>
    public Task<TableEcran?> RubriqueAsync(string empreinteJeton, Guid officine, Rubrique rubrique, int page, int taille, CancellationToken ct) =>
        LireOuvertAsync(empreinteJeton, officine, rubrique.Pagine
            ? ($"SELECT * FROM {rubrique.Fonction}($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)])
            : ($"SELECT * FROM {rubrique.Fonction}($1)", [Texte(empreinteJeton)]), ct);

    /// <summary>Lot S7.5 (script central 036) : résumé des lignes absentes de l'officine (une ligne : nombres, dernier chargement, cause
    /// la plus fréquente) ; null si l'ouverture est refusée par la base.</summary>
    public Task<TableEcran?> LignesAbsentesResumeAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireOuvertAsync(empreinteJeton, officine, ("SELECT * FROM cloud_ecran_lignes_absentes_resume($1)", [Texte(empreinteJeton)]), ct);

    // ------------------------------------------------------------------ titulaire (script central 032)
    // L'officine est ouverte PAR LA BASE dans chaque fonction (cloud_ecran_ouvrir, rattachement et droit vérifiés) : aucune ligne si refusé.
    public Task<TableEcran> TitulaireOfficinesAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_officines($1)", [Texte(empreinteJeton)], ct);

    public Task<TableEcran> TitulaireTableauAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_tableau($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    // Script central 139 : colonne « motif » (libellé seulement : le texte saisi par l'éditeur reste dans son propre journal) ; lecture tracée
    public Task<TableEcran> TitulaireJournalAsync(string empreinteJeton, Guid officine, int page, int taille, CancellationToken ct, FiltreListe? filtre = null) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_journal_motif($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Uuid(officine), Date(filtre?.Du), Date(filtre?.Au), Entier(page), Entier(taille)], ct);

    // Lot S7.3 (script central 034) : vue d'ensemble (une ligne par officine, total fait par VueEnsemble) et ordres du titulaire
    public Task<TableEcran> TitulaireEnsembleAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_ensemble($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Lot S7.5 (script central 036) : lignes absentes et tables concernées, d'une officine ou (null) de toutes celles du compte
    /// avec le droit « consulter » ; NULL de la base = non disponible (aucun chargement complet terminé).</summary>
    public Task<TableEcran> TitulaireLignesAbsentesAsync(string empreinteJeton, Guid? officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT id, lignes, tables FROM cloud_ecran_titulaire_lignes_absentes($1, $2)",
            [Texte(empreinteJeton), new NpgsqlParameter { Value = officine is { } o ? (object)o : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid }], ct);

    public Task<TableEcran> TitulaireOrdresAsync(string empreinteJeton, Guid officine, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_ordres($1, $2, $3, $4)", [Texte(empreinteJeton), Uuid(officine), Entier(page), Entier(taille)], ct);

    /// <summary>Droit accordé au compte sur une officine rattachée (lu par cloud_ecran_titulaire_officines) : distingue « aucun ordre » d'un refus.</summary>
    public async Task<bool> TitulaireDroitAsync(string empreinteJeton, Guid officine, string droit, CancellationToken ct)
    {
        var t = await TitulaireOfficinesAsync(empreinteJeton, ct);
        return t.Lignes.Any(l => t.Valeur(l, "id") is Guid g && g == officine && t.Valeur(l, "droits") is string d && d.Split(',').Contains(droit));
    }

    /// <summary>Ordre du titulaire (liste fermée, droit « ordres », code de confirmation : seule son empreinte part vers la base).</summary>
    public async Task<string> CreerOrdreTitulaireAsync(string empreinteJeton, Guid officine, string? type, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_creer_ordre($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(type is { Length: <= 40 } ? type : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // Lot S7.4 (script central 035) : réglages communs du titulaire (liste fermée, droit « ordres » sur chaque officine, tout ou rien)
    /// <summary>Envoi d'un jeu (données reglages-v1 déjà contrôlées par l'écran, revérifiées par la base) ; seule l'empreinte du code part.</summary>
    public async Task<(string Statut, Guid? Officine, int Ordres)> EnvoyerReglagesAsync(string empreinteJeton, IReadOnlyList<Guid> officines, string reglagesJson,
        string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, officine_id, ordres FROM cloud_ecran_titulaire_envoyer_reglages($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = officines.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
        cmd.Parameters.Add(new NpgsqlParameter { Value = reglagesJson, NpgsqlDbType = NpgsqlDbType.Jsonb });
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? 0 : r.GetInt32(2));
    }

    /// <summary>Mes envois de réglages communs (officines encore rattachées avec le droit « ordres ») : une ligne par officine.</summary>
    public Task<TableEcran> TitulaireReglagesEnvoisAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reglages_envois($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    /// <summary>Rattachement par code : seule l'empreinte du code saisi part vers la base (null si la saisie n'est pas un code : refus compté).</summary>
    public async Task<(string Statut, Guid? Officine)> RattacherAsync(string empreinteJeton, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut, officine_id FROM cloud_ecran_rattacher($1, $2)", empreinteJeton, empreinteCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1));
    }

    // ------------------------------------------------------------------ actions
    public async Task<(string Statut, Guid? Officine)> CreerOfficineAsync(string jeton, string? code, string? motif, string? libelle, string? confirmation,
        string serveur, string empreinteActivation, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut, officine_id FROM cloud_ecran_creer_officine($1, $2, $3, $4, $5, $6, $7)",
            jeton, code, motif, libelle, confirmation, serveur, empreinteActivation);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1));
    }

    public Task<string?> NouveauCodeActivationAsync(string jeton, Guid officine, string? code, string? motif, string? confirmation, string serveur,
        string empreinteActivation, CancellationToken ct) =>
        ActionOuverteAsync(jeton, officine, "SELECT statut FROM cloud_ecran_nouveau_code_activation($1, $2, $3, $4, $5, $6)",
            [jeton, code, motif, confirmation, serveur, empreinteActivation], ct);

    public Task<string?> RevoquerCertificatAsync(string jeton, Guid officine, string? code, string? motif, string? empreinteCourte, string? confirmation,
        CancellationToken ct) =>
        ActionOuverteAsync(jeton, officine, "SELECT statut FROM cloud_ecran_revoquer_certificat($1, $2, $3, $4, $5)",
            [jeton, code, motif, empreinteCourte, confirmation], ct);

    public Task<string?> RevoquerServeurAsync(string jeton, Guid officine, string? code, string? motif, string serveur, string? confirmation, CancellationToken ct) =>
        ActionOuverteAsync(jeton, officine, "SELECT statut FROM cloud_ecran_revoquer_serveur($1, $2, $3, $4, $5)",
            [jeton, code, motif, serveur, confirmation], ct);

    // ------------------------------------------------------------------ envoi des codes et comptes (lot S7.6, script central 037)
    /// <summary>Réglage lu par l'éditeur : jamais le mot de passe, seulement « renseigné oui/non » (une ligne).</summary>
    public Task<TableEcran> ReglageEnvoiCodesAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_facteur_reglage_lire($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Réglage pour l'envoi d'un code (mot de passe CHIFFRÉ seulement) ; null sans session valable.</summary>
    public async Task<ReglageEnvoiCodes?> ReglageEnvoiAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = Commande("""
            SELECT canal, smtp_serveur, smtp_port, smtp_tls, smtp_identifiant, smtp_expediteur, smtp_mot_de_passe_chiffre, complet
            FROM cloud_ecran_facteur_reglage_envoi($1)
            """, empreinteJeton);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        string? T(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return new ReglageEnvoiCodes(r.GetString(0), T(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.GetString(3), T(4), T(5), T(6), r.GetBoolean(7));
    }

    /// <summary>Enregistrement du réglage (code de second facteur ; mot de passe CHIFFRÉ ou null = inchangé) ; rend le statut de la base.</summary>
    public async Task<string> EnregistrerReglageEnvoiCodesAsync(string empreinteJeton, string? empreinteCode, string? canal, string? serveur, int? port,
        string? tls, string? identifiant, string? expediteur, string? motDePasseChiffre, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_facteur_reglage_enregistrer($1, $2, $3, $4, $5, $6, $7, $8, $9)");
        foreach (var v in new[] { empreinteJeton, empreinteCode, canal, serveur }) cmd.Parameters.Add(Texte(v));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)port ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        foreach (var v in new[] { tls, identifiant, expediteur, motDePasseChiffre }) cmd.Parameters.Add(Texte(v));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Résultat d'un envoi au journal des accès (événement et objet de la liste fermée du script 037).</summary>
    public async Task NoterEnvoiAsync(string empreinteJeton, string evenement, string objet, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT cloud_ecran_facteur_noter_envoi($1, $2, $3)", empreinteJeton, evenement, objet);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Comptes distants vus par l'éditeur (contact masqué ; script central 040 : état du mot de passe), page par page.</summary>
    public Task<TableEcran> ComptesAsync(string empreinteJeton, int page, int taille, CancellationToken ct, FiltreListe? filtre = null) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_comptes_liste_filtre($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(filtre?.Texte), Texte(filtre?.Role), Texte(filtre?.Etat), Entier(page), Entier(taille)], ct);

    /// <summary>Contact d'un compte (vide = inchangé, « - » = retiré ; code de second facteur) ; rend le statut de la base.</summary>
    public async Task<string> ModifierContactAsync(string empreinteJeton, string? empreinteCode, Guid compte, string? email, string? telephone, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_facteur_compte_contact($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(Uuid(compte));
        cmd.Parameters.Add(Texte(email is { Length: <= 254 } ? email : email is null ? null : "invalide"));
        cmd.Parameters.Add(Texte(telephone is { Length: <= 40 } ? telephone : telephone is null ? null : "invalide"));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ reste S7.2 et S7.3 (script central 038)
    /// <summary>
    /// Remise à zéro du mot de passe d'un autre compte par l'éditeur : seule l'empreinte BCrypt du mot de passe provisoire part vers
    /// la base (jamais le mot de passe) ; motif, identifiant ressaisi, empreinte du code de confirmation. Rend le statut de la base.
    /// </summary>
    public async Task<string> RemettreMotDePasseAsync(string empreinteJeton, string? empreinteCode, Guid compte, string? motif, string? confirmation,
        string empreinteBcrypt, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_remise_mot_de_passe($1, $2, $3, $4, $5, $6)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(Uuid(compte));
        cmd.Parameters.Add(Texte(motif is { Length: <= 400 } ? motif : null));
        cmd.Parameters.Add(Texte(confirmation is { Length: <= 100 } ? confirmation : null));
        cmd.Parameters.Add(Texte(empreinteBcrypt));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Script central 039 : compte distant créé par l'éditeur (mot de passe provisoire : empreinte BCrypt seulement) ; statut et n° du compte.</summary>
    public async Task<(string Statut, Guid? Compte)> CreerCompteAsync(string empreinteJeton, string? empreinteCode, string? identifiant, string? nom, string? role,
        string? telephone, string? email, string empreinteBcrypt, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, compte FROM cloud_ecran_compte_creer($1, $2, $3, $4, $5, $6, $7, $8)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(Texte(identifiant is { Length: <= 100 } ? identifiant : null));
        cmd.Parameters.Add(Texte(nom is { Length: <= 200 } ? nom : null));
        cmd.Parameters.Add(Texte(role is { Length: <= 20 } ? role : null));
        cmd.Parameters.Add(Texte(telephone is { Length: <= 30 } ? telephone : null));
        cmd.Parameters.Add(Texte(email is { Length: <= 300 } ? email : null));
        cmd.Parameters.Add(Texte(empreinteBcrypt));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1));
    }

    /// <summary>Retrait d'un rattachement par le titulaire lui-même (nom de l'officine ressaisi, code) ; statut et nombre d'ordres annulés.</summary>
    public async Task<(string Statut, int OrdresAnnules)> RetirerRattachementAsync(string empreinteJeton, Guid officine, string? confirmation, string? empreinteCode,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, ordres_annules FROM cloud_ecran_titulaire_retirer_officine($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(confirmation is { Length: <= 300 } ? confirmation : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? 0 : r.GetInt32(1));
    }

    /// <summary>Message à afficher sur les postes d'une officine (texte déjà contrôlé par l'écran, revérifié par la base) ; rend le statut.</summary>
    public async Task<string> EnvoyerMessageAsync(string empreinteJeton, Guid officine, string? texte, int jours, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_envoyer_message($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(texte is { Length: <= 1000 } ? texte : null));
        cmd.Parameters.Add(Entier(jours));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ réseau d'officines RS3a (script central 047)
    // L'officine est ouverte PAR LA BASE (rattachement et droit « ordres ») : aucune ligne si refusé.
    /// <summary>Réseaux par défaut de l'officine (un par niveau), adhésion, charte courante et sa signature.</summary>
    public Task<TableEcran> TitulaireReseauxAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseaux($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Script central 056 : résumé des réseaux de chaque officine du compte (menu « Réseaux ») ; accès = droit « reseaux » ou
    /// « ordres » ; sans accès, la ligne n'a aucun compte.</summary>
    public Task<TableEcran> TitulaireReseauxResumeAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseaux_resume($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Script central 057 : une partie de la charte, ENREGISTRÉE comme lue par ce compte pour cette officine (sauf si la charte est déjà
    /// signée) et notée au journal des accès ; partie ramenée dans 1..parties par la base ; aucune ligne si refusé ou version périmée.</summary>
    public Task<TableEcran> TitulaireCharteLireAsync(string empreinteJeton, Guid officine, int version, int partie, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_charte_lire($1, $2, $3, $4)",
            [Texte(empreinteJeton), Uuid(officine), Entier(version), Entier(partie)], ct);

    /// <summary>Charte courante (texte) et sa signature pour l'officine.</summary>
    public Task<TableEcran> TitulaireCharteAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_charte($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Signature de la charte (version lue à l'écran, case cochée) ; seule l'empreinte du code part vers la base.</summary>
    public async Task<string> SignerCharteAsync(string empreinteJeton, Guid officine, int? version, bool coche, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_signer_charte($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)version ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = coche, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Adhésion (adherer = true) ou départ d'un réseau par défaut, désigné par son niveau ; rend le statut.</summary>
    public async Task<string> ReseauDefautAsync(string empreinteJeton, Guid officine, bool adherer, string? niveau, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(adherer
            ? "SELECT statut FROM cloud_ecran_titulaire_adherer_reseau($1, $2, $3, $4)"
            : "SELECT statut FROM cloud_ecran_titulaire_quitter_reseau($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(niveau is { Length: <= 20 } ? niveau : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ réseaux d'entraide RS3b (script central 049)
    // L'officine est ouverte PAR LA BASE (rattachement et droit « ordres ») : aucune ligne si refusé.
    public Task<TableEcran> EntraideReseauxAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_entraide_reseaux($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    public Task<TableEcran> EntraideDemandesAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_entraide_demandes($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    public Task<TableEcran> EntraideListeAsync(string empreinteJeton, Guid officine, string? recherche, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_entraide_liste($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Uuid(officine), Texte(recherche is { Length: <= 60 } ? recherche : null), Entier(page), Entier(taille)], ct);

    /// <summary>Création d'un réseau d'entraide (intitulé et visibilité revérifiés par la base) ; rend le statut et le réseau créé.</summary>
    public async Task<(string Statut, Guid? Reseau)> EntraideCreerAsync(string empreinteJeton, Guid officine, string? intitule, string? visibilite,
        string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, reseau_id FROM cloud_ecran_titulaire_entraide_creer($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(intitule is { Length: <= 200 } ? intitule : null));
        cmd.Parameters.Add(Texte(visibilite is "public" or "prive" ? visibilite : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1));
    }

    /// <summary>Demande d'entrée depuis la liste publique, invitation créée par un membre ou départ (réseau désigné) ; rend le statut.</summary>
    public async Task<string> EntraideReseauAsync(string fonction, string empreinteJeton, Guid officine, Guid reseau, string? empreinteInvitation,
        string? empreinteCode, CancellationToken ct)
    {
        var sql = fonction switch
        {
            "demander" => "SELECT statut FROM cloud_ecran_titulaire_entraide_demander($1, $2, $3, $4)",
            // Départ qui dissout le réseau (E6) : « ok_dissous »
            "quitter" => "SELECT CASE WHEN statut = 'ok' AND dissous THEN 'ok_dissous' ELSE statut END FROM cloud_ecran_titulaire_entraide_quitter($1, $2, $3, $4)",
            "inviter" => "SELECT statut FROM cloud_ecran_titulaire_entraide_inviter($1, $2, $3, $5, $4)",
            _ => throw new ArgumentOutOfRangeException(nameof(fonction)),
        };
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Uuid(reseau));
        cmd.Parameters.Add(Texte(empreinteCode));
        if (fonction == "inviter") cmd.Parameters.Add(Texte(empreinteInvitation));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Demande d'entrée par code d'invitation (empreinte seule) ; rend le statut.</summary>
    public async Task<string> EntraideRejoindreAsync(string empreinteJeton, Guid officine, string? empreinteInvitation, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_entraide_rejoindre($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(empreinteInvitation));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Réponse d'un membre à une demande d'entrée ; rend le statut et l'état de la demande (ouverte, acceptee, refusee).</summary>
    public async Task<(string Statut, string? Etat)> EntraideRepondreAsync(string empreinteJeton, Guid officine, long demande, bool accepte, string? empreinteCode,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, etat FROM cloud_ecran_titulaire_entraide_repondre($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(new NpgsqlParameter { Value = demande, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = accepte, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1));
    }

    // ------------------------------------------------------------------ votes, signalements, plaintes et sanctions RS3c (script central 053)
    // L'officine est ouverte PAR LA BASE (rattachement et droit « ordres ») : aucune ligne si refusé. Bulletins jamais rendus un par un.
    public Task<TableEcran> ReseauVotesAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseau_votes($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    public Task<TableEcran> ReseauMembresAsync(string empreinteJeton, Guid officine, Guid entraide, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseau_membres($1, $2, $3)", [Texte(empreinteJeton), Uuid(officine), Uuid(entraide)], ct);

    public Task<TableEcran> ReseauSignalementsAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseau_signalements($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    public Task<TableEcran> ReseauPlaintesAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseau_plaintes($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Proposition d'un vote (expulsion, intitulé, visibilité) ; rend le statut.</summary>
    public async Task<string> ReseauProposerVoteAsync(string empreinteJeton, Guid officine, Guid entraide, string? objet, Guid? vise, string? valeur,
        string? categorie, string? texte, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_reseau_proposer_vote($1, $2, $3, $4, $5, $6, $7, $8, $9)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Uuid(entraide));
        cmd.Parameters.Add(Texte(objet is "expulsion" or "intitule" or "visibilite" ? objet : null));
        cmd.Parameters.Add(new NpgsqlParameter { Value = vise is { } v ? v : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(Texte(valeur is { Length: <= 200 } ? valeur : null));
        cmd.Parameters.Add(Texte(categorie is { Length: <= 40 } ? categorie : null));
        cmd.Parameters.Add(Texte(texte is { Length: <= 1000 } ? texte : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Bulletin (pour, contre, abstention) ou réponse du membre visé (texte) à un vote ; rend le statut.</summary>
    public async Task<string> ReseauVoteAsync(bool reponse, string empreinteJeton, Guid officine, long vote, string? valeur, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(reponse
            ? "SELECT statut FROM cloud_ecran_titulaire_reseau_repondre_vote($1, $2, $3, $4, $5)"
            : "SELECT statut FROM cloud_ecran_titulaire_reseau_voter($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(new NpgsqlParameter { Value = vote, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(Texte(valeur is { Length: <= 2000 } ? valeur : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Plainte contre un membre d'un réseau d'entraide commun, vérifiée tout de suite par la base ; rend le statut et le résultat.</summary>
    public async Task<(string Statut, string? Resultat)> ReseauPorterPlainteAsync(string empreinteJeton, Guid officine, Guid entraide, Guid vise,
        IReadOnlyList<string> faits, string? texte, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, resultat FROM cloud_ecran_titulaire_reseau_porter_plainte($1, $2, $3, $4, $5, $6, $7)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Uuid(entraide));
        cmd.Parameters.Add(Uuid(vise));
        cmd.Parameters.Add(new NpgsqlParameter { Value = faits.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        cmd.Parameters.Add(Texte(texte is { Length: <= 1000 } ? texte : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1));
    }

    /// <summary>Éditeur : dossiers de récidive des réseaux par défaut (a + c).</summary>
    public Task<TableEcran> EditeurDossiersReseauAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_reseau_dossiers($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    /// <summary>Éditeur : décision sur un dossier (exclusion de 6 mois ou classement, motif notifié) ; rend le statut.</summary>
    public async Task<string> EditeurDeciderDossierAsync(string empreinteJeton, long dossier, string? decision, string? texte, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_editeur_reseau_decider($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = dossier, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(Texte(decision is "exclusion" or "classe" ? decision : null));
        cmd.Parameters.Add(Texte(texte is { Length: <= 1000 } ? texte : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ demandes pour faute grave (script central 060)
    /// <summary>Demande d'expulsion pour faute grave (membre, droit « reseaux », code de confirmation) ; rend le statut.</summary>
    public async Task<string> ReseauFauteGraveAsync(string empreinteJeton, Guid officine, Guid entraide, Guid? vise, string? motif, string? faits,
        string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_reseau_faute_grave($1, $2, $3, $4, $5, $6, $7)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Uuid(entraide));
        cmd.Parameters.Add(new NpgsqlParameter { Value = vise is { } v ? v : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(Texte(motif is { Length: <= 40 } ? motif : null));
        cmd.Parameters.Add(Texte(faits is { Length: <= 1000 } ? faits : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Demandes pour faute grave déposées par l'officine, avec la décision de l'éditeur (50 au plus).</summary>
    public Task<TableEcran> ReseauFautesAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_reseau_fautes($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Éditeur : demandes pour faute grave, les ouvertes d'abord (une page).</summary>
    public Task<TableEcran> EditeurFautesAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_reseau_fautes($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    /// <summary>Éditeur : décision « prouvee » ou « non_prouvee » avec son motif (notifiée à l'officine) ; rend le statut.</summary>
    public async Task<string> EditeurDeciderFauteAsync(string empreinteJeton, long faute, string? decision, string? texte, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_editeur_reseau_faute_decider($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = faute, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(Texte(decision is "prouvee" or "non_prouvee" ? decision : null));
        cmd.Parameters.Add(Texte(texte is { Length: <= 1000 } ? texte : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ référentiels proposés par le central, RS3d (script central 051)
    /// <summary>Écarts des référentiels de l'officine (une ligne par référentiel) ; aucune ligne si l'ouverture est refusée (droit « ordres »).</summary>
    public Task<TableEcran> TitulaireReferentielsAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_referentiels($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Proposition de mise à jour (ordre(s) « referentiel ») ; seule l'empreinte du code part vers la base. Rend le statut.</summary>
    public async Task<(string Statut, int Ordres)> ProposerReferentielAsync(string empreinteJeton, Guid officine, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, ordres FROM cloud_ecran_titulaire_proposer_referentiel($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? 0 : r.GetInt32(1));
    }

    // ------------------------------------------------------------------ éditeur : noms refusés et référence des référentiels (script central 052)
    /// <summary>Noms refusés des réseaux d'entraide (filtre sur la forme normalisée, catégorie facultative), avec les réseaux concernés.</summary>
    public Task<TableEcran> NomsRefusesAsync(string empreinteJeton, string? recherche, string? categorie, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_nomrefuse_liste($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(recherche is { Length: <= 60 } ? recherche : null), Texte(categorie is { Length: <= 20 } ? categorie : null),
             Entier(page), Entier(taille)], ct);

    /// <summary>Ajout d'un nom refusé (libellé et catégorie revérifiés par la base) ; seule l'empreinte du code part. Rend le statut.</summary>
    public async Task<string> AjouterNomRefuseAsync(string empreinteJeton, string? libelle, string? categorie, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut FROM cloud_ecran_nomrefuse_ajouter($1, $2, $3, $4)", empreinteJeton,
            libelle is { Length: <= 200 } ? libelle : null, categorie is { Length: <= 20 } ? categorie : null, empreinteCode);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Retrait d'un nom refusé, désigné par sa forme normalisée ; rend le statut.</summary>
    public async Task<string> RetirerNomRefuseAsync(string empreinteJeton, string? forme, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut FROM cloud_ecran_nomrefuse_retirer($1, $2, $3)", empreinteJeton,
            forme is { Length: <= 200 } ? forme : null, empreinteCode);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ éditeur : interrupteur « RS4 activé » (script central 062)
    /// <summary>Interrupteur de la recherche dans les réseaux par défaut et d'entraide (faux par défaut) et limites par défaut, en lecture seule.</summary>
    public Task<TableEcran> EtatRs4Async(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_reseau_rs4_etat($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Active ou désactive la recherche dans les réseaux (code de confirmation exigé) ; rend le statut de la base.</summary>
    public async Task<string> ReglerRs4Async(string empreinteJeton, bool? active, bool conditionsLevees, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_editeur_reseau_rs4_regler($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = active is { } a ? a : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = conditionsLevees, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Limites par défaut de la recherche dans les réseaux (une valeur absente ou illisible part en NULL : la base refuse) ; rend le statut.</summary>
    public async Task<string> ReglerLimitesRs4Async(string empreinteJeton, int?[] valeurs, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_editeur_reseau_rs4_limites($1, $2, $3, $4, $5, $6, $7)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        foreach (var v in valeurs) cmd.Parameters.Add(new NpgsqlParameter { Value = v is { } n ? n : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Versions publiées de la référence des référentiels (la plus récente d'abord, la courante marquée).</summary>
    public Task<TableEcran> VersionsReferenceAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_reference_versions($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    /// <summary>Publication d'une nouvelle version de la référence (source obligatoire) ; rend le statut et la nouvelle version.</summary>
    public async Task<(string Statut, int? Version)> PublierReferenceAsync(string empreinteJeton, string? source, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut, version FROM cloud_ecran_reference_publier($1, $2, $3)", empreinteJeton,
            source is { Length: <= 1000 } ? source : null, empreinteCode);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1));
    }

    // ------------------------------------------------------------------ import de comptes et durée du provisoire (script central 040)
    /// <summary>Aperçu d'un import (aucun code) : statut de chaque ligne (n° de ligne du fichier → statut de la base).</summary>
    public async Task<Dictionary<int, string>> ApercuImportAsync(string empreinteJeton, string lignesJson, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT numero, statut FROM cloud_ecran_comptes_apercu($1, $2)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Json(lignesJson));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var statuts = new Dictionary<int, string>();
        while (await r.ReadAsync(ct)) { if (!r.IsDBNull(0)) statuts.TryAdd(r.GetInt32(0), r.GetString(1)); }
        return statuts;
    }

    /// <summary>
    /// Import tout ou rien (un seul code) : chaque ligne porte l'empreinte BCrypt de son mot de passe provisoire. Rend les lignes de la
    /// base : (n°, ok, compte) à la réussite ; (n°, statut, null) si une ligne est refusée ; (null, statut du code) sinon.
    /// </summary>
    public async Task<IReadOnlyList<(int? Numero, string Statut, Guid? Compte)>> ImporterComptesAsync(string empreinteJeton, string? empreinteCode,
        string lignesJson, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT numero, statut, compte FROM cloud_ecran_comptes_importer($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(Json(lignesJson));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var lignes = new List<(int?, string, Guid?)>();
        while (await r.ReadAsync(ct)) lignes.Add((r.IsDBNull(0) ? null : r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetGuid(2)));
        return lignes;
    }

    /// <summary>Contact d'un compte remis à zéro il y a 2 minutes au plus (envoi de l'identifiant et du mot de passe) ; null sinon.</summary>
    public async Task<(string Identifiant, string Role, string? Email, string? Telephone)?> DestinataireRemiseAsync(string empreinteJeton, Guid compte,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT identifiant, role, email, telephone FROM cloud_ecran_comptes_destinataire_remise($1, $2)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(compte));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return (r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3));
    }

    /// <summary>Résultat de l'envoi de l'identifiant (e-mail) ou du mot de passe (SMS) d'un compte au journal des accès (liste fermée).</summary>
    public async Task NoterEnvoiCompteAsync(string empreinteJeton, Guid compte, string evenement, string objet, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_comptes_noter_envoi($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(compte));
        cmd.Parameters.Add(Texte(evenement));
        cmd.Parameters.Add(Texte(objet));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Durée de vie (jours) d'un mot de passe provisoire non utilisé.</summary>
    public async Task<int> DureeProvisoireAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT cloud_ecran_provisoire_duree_lire($1)", empreinteJeton);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Durée enregistrée (1 à 30 jours, code de confirmation) ; rend le statut de la base.</summary>
    public async Task<string> EnregistrerDureeProvisoireAsync(string empreinteJeton, string? empreinteCode, int? jours, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_provisoire_duree_enregistrer($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)jours ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Déconnexion après inactivité (minutes) : éditeur, titulaire.</summary>
    public async Task<(int Editeur, int Titulaire)> InactiviteAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT inactivite_editeur_minutes, inactivite_titulaire_minutes FROM cloud_ecran_inactivite_lire($1)", empreinteJeton);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) && !r.IsDBNull(0) && !r.IsDBNull(1) ? (r.GetInt32(0), r.GetInt32(1)) : (15, 30);
    }

    /// <summary>Inactivité enregistrée (5 à 60 minutes par rôle, code de confirmation) ; rend le statut de la base.</summary>
    public async Task<string> EnregistrerInactiviteAsync(string empreinteJeton, string? empreinteCode, int? editeur, int? titulaire, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_inactivite_enregistrer($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(empreinteCode));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)editeur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)titulaire ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ pharmacies de garde (scripts centraux 063 et 064)
    /// <summary>
    /// Accès à l'écran des gardes : l'éditeur, ou un compte titulaire désigné responsable de zone (la base refuse tout autre : 42501). Rend aussi les
    /// zones du responsable (libellés) ; l'éditeur n'en a pas (il couvre tout).
    /// </summary>
    public async Task<(bool Autorise, bool Editeur, IReadOnlyList<string> Zones)> GardeAccesAsync(string empreinteJeton, CancellationToken ct)
    {
        try
        {
            var t = await LireAsync(null, null, "SELECT editeur, zone FROM cloud_ecran_garde_mes_zones($1)", [Texte(empreinteJeton)], ct);
            var editeur = t.Lignes.Count > 0 && t.Valeur(t.Lignes[0], "editeur") is true;
            return (true, editeur, t.Lignes.Select(l => t.Valeur(l, "zone") as string).OfType<string>().ToList());
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return (false, false, []);
        }
    }

    /// <summary>
    /// Code → nom des wilayas (script central 090) pour afficher « 16 · Alger » ; toute session ouverte. Lecture impossible (script 090
    /// absent ou retiré) : dictionnaire vide, les écrans montrent alors le code seul, sans erreur.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> WilayasAsync(string empreinteJeton, CancellationToken ct)
    {
        try
        {
            var t = await LireAsync(null, null, "SELECT wilaya_code, wilaya_nom FROM cloud_ecran_wilayas($1)", [Texte(empreinteJeton)], ct);
            return t.Lignes.Where(l => t.Valeur(l, "wilaya_code") is string && t.Valeur(l, "wilaya_nom") is string)
                .ToDictionary(l => (string)t.Valeur(l, "wilaya_code")!, l => (string)t.Valeur(l, "wilaya_nom")!);
        }
        catch (PostgresException) { return new Dictionary<string, string>(); }
    }

    /// <summary>Zones (wilayas, daïras, communes) proposées à la désignation d'un responsable : éditeur seulement.</summary>
    public async Task<IReadOnlyList<string>> GardeZonesAsync(string empreinteJeton, CancellationToken ct) =>
        await Libelles("SELECT libelle FROM cloud_ecran_garde_zones($1)", empreinteJeton, ct);

    /// <summary>Pharmacies que l'acteur peut inscrire (« Nom · Commune », 500 au plus).</summary>
    public async Task<IReadOnlyList<string>> GardePharmaciesAsync(string empreinteJeton, CancellationToken ct) =>
        await Libelles("SELECT libelle FROM cloud_ecran_garde_pharmacies($1)", empreinteJeton, ct);

    private async Task<IReadOnlyList<string>> Libelles(string sql, string empreinteJeton, CancellationToken ct)
    {
        var t = await LireAsync(null, null, sql, [Texte(empreinteJeton)], ct);
        return t.Lignes.Select(l => t.Valeur(l, "libelle") as string).OfType<string>().ToList();
    }

    public Task<TableEcran> GardeResponsablesAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_garde_responsables($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    /// <summary>Désignation d'un responsable de zone (éditeur, code de confirmation) ; rend le statut de la base.</summary>
    public async Task<string> GardeDesignerAsync(string empreinteJeton, string? identifiant, string? zone, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = Commande("SELECT statut FROM cloud_ecran_garde_responsable_designer($1, $2, $3, $4)", empreinteJeton,
            identifiant is { Length: <= 100 } ? identifiant : null, zone is { Length: <= 200 } ? zone : null, empreinteCode);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string> GardeRetirerResponsableAsync(string empreinteJeton, long id, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_garde_responsable_retirer($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(id));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Gardes des zones de l'acteur (toutes pour l'éditeur) du jour « du » au jour « au » inclus ; type facultatif.</summary>
    public Task<TableEcran> GardeZoneListeAsync(string empreinteJeton, DateOnly? du, DateOnly? au, string? type, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_garde_zone_liste($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Date(du), Date(au), Texte(type is { Length: <= 20 } ? type : null), Entier(page), Entier(taille)], ct);

    /// <summary>Ajout d'une garde (heure d'Algérie, contrôles de la base avant le code) ; rend le statut.</summary>
    public async Task<string> GardeAjouterAsync(string empreinteJeton, string? pharmacie, string? zone, string? type, DateTime? debut, DateTime? fin,
        string? empreinteCode, CancellationToken ct)
    {
        try
        {
            await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_garde_ajouter($1, $2, $3, $4, $5, $6, $7)");
            cmd.Parameters.Add(Texte(empreinteJeton));
            cmd.Parameters.Add(Texte(pharmacie is { Length: <= 300 } ? pharmacie : null));
            cmd.Parameters.Add(Texte(zone is { Length: <= 20 } ? zone : null));
            cmd.Parameters.Add(Texte(type is { Length: <= 20 } ? type : null));
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)debut ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Timestamp });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)fin ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Timestamp });
            cmd.Parameters.Add(Texte(empreinteCode));
            return (string)(await cmd.ExecuteScalarAsync(ct))!;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return "refuse";   // compte ni éditeur ni responsable de zone : la base refuse, le refus est noté au journal par la base
        }
    }

    public async Task<string> GardeRetirerAsync(string empreinteJeton, long garde, string? empreinteCode, CancellationToken ct)
    {
        try
        {
            await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_garde_retirer($1, $2, $3)");
            cmd.Parameters.Add(Texte(empreinteJeton));
            cmd.Parameters.Add(Bigint(garde));
            cmd.Parameters.Add(Texte(empreinteCode));
            return (string)(await cmd.ExecuteScalarAsync(ct))!;
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return "refuse";
        }
    }

    // Import d'une liste officielle (064) : dépôt par l'éditeur ou un responsable, décision de l'éditeur seul
    public async Task<(string Statut, long? Lot, int? Lignes, int? Valides)> GardeImportDeposerAsync(string empreinteJeton, string? organisme, string? fichier, string lignesJson,
        CancellationToken ct)
    {
        try
        {
            await using var cmd = db.CreateCommand("SELECT statut, lot, lignes, valides FROM cloud_ecran_garde_import_deposer($1, $2, $3, $4)");
            cmd.Parameters.Add(Texte(empreinteJeton));
            cmd.Parameters.Add(Texte(organisme is { Length: <= 300 } ? organisme : null));
            cmd.Parameters.Add(Texte(fichier is { Length: <= 300 } ? fichier : null));
            cmd.Parameters.Add(Json(lignesJson));
            await using var r = await cmd.ExecuteReaderAsync(ct);
            await r.ReadAsync(ct);
            return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt32(3));
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return ("refuse", null, null, null);
        }
    }

    public Task<TableEcran> GardeImportLotsAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_garde_import_lots($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    public Task<TableEcran> GardeImportLignesAsync(string empreinteJeton, long lot, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_garde_import_lignes($1, $2, $3, $4)", [Texte(empreinteJeton), Bigint(lot), Entier(page), Entier(taille)], ct);

    public async Task<(string Statut, int? Publiees, int? Ignorees)> GardeImportPublierAsync(string empreinteJeton, long lot, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, publiees, ignorees FROM cloud_ecran_garde_import_publier($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(lot));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2));
    }

    public async Task<string> GardeImportRejeterAsync(string empreinteJeton, long lot, string? motif, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_garde_import_rejeter($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(lot));
        cmd.Parameters.Add(Texte(motif is { Length: <= 400 } ? motif : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // Titulaire (droit « reseaux » sur l'officine) : ses gardes, le tableau de sa zone, confirmation
    public Task<TableEcran> TitulaireGardesAsync(string empreinteJeton, Guid officine, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_gardes($1, $2, $3, $4)", [Texte(empreinteJeton), Uuid(officine), Entier(page), Entier(taille)], ct);

    public Task<TableEcran> TitulaireGardeTableauAsync(string empreinteJeton, Guid officine, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_garde_tableau($1, $2, $3, $4)", [Texte(empreinteJeton), Uuid(officine), Entier(page), Entier(taille)], ct);

    public async Task<string> TitulaireGardeConfirmerAsync(string empreinteJeton, Guid officine, long garde, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_titulaire_garde_confirmer($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Bigint(garde));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ------------------------------------------------------------------ éditeur : Tracodex Qarib, vitrine publique (scripts centraux 080 et 083)
    // Noms de fonctions fixés ici, jamais saisis ; chaque fonction exige la session de l'ÉDITEUR (revérifiée par la base) ; les contrôles de
    // forme passent AVANT le code de confirmation, dont seule l'empreinte part.

    /// <summary>État de Tracodex Qarib : interrupteur, seuils, charte, dernier envoi, alerte (une ligne).</summary>
    public Task<TableEcran> VitrineEtatAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_etat($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Alerte de publication (script 088) : interrupteur ouvert et aucun envoi abouti depuis 30 minutes ; cause, dernier envoi réussi (une ligne).</summary>
    public Task<TableEcran> VitrineAlerteAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_alerte($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Nombre d'officines par motif de publication (« publiee » ou le motif du retrait).</summary>
    public Task<TableEcran> VitrineMotifsAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_motifs($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Ouvre ou coupe Tracodex Qarib (code de confirmation exigé ; l'ouverture exige les conditions R1, R4 et R7 levées) ; rend le statut.</summary>
    public async Task<string> VitrineReglerAsync(string empreinteJeton, bool? active, bool conditionsLevees, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_regler($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = active is { } a ? a : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = conditionsLevees, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Seuils (validité des gardes en heures, silence d'une officine en jours) ; une valeur illisible part en NULL : la base refuse ; rend le statut.</summary>
    public async Task<string> VitrineSeuilsAsync(string empreinteJeton, int? gardesHeures, int? silenceJours, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_seuils($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = gardesHeures is { } g ? g : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = silenceJours is { } s ? s : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Diffusion de Tracodex Qarib (script 084) : adresse officielle, option « QR sur les tickets », textes fr et ar (une ligne).</summary>
    public Task<TableEcran> VitrineDiffusionAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_diffusion($1)", [Texte(empreinteJeton)], ct);

    /// <summary>
    /// Règle la diffusion (script 084) : adresse https (vide = non réglée), option des tickets, textes fr et ar ; les contrôles de forme sont faits par
    /// la base AVANT le code de confirmation ; rend le statut.
    /// </summary>
    public async Task<string> VitrineDiffusionReglerAsync(string empreinteJeton, string? adresse, bool qrTicket, string? texteFr, string? texteAr, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_diffusion_regler($1, $2, $3, $4, $5, $6)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(adresse is { Length: <= 400 } ? adresse : null));
        cmd.Parameters.Add(new NpgsqlParameter { Value = qrTicket, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(texteFr is { Length: <= 400 } ? texteFr : null));
        cmd.Parameters.Add(Texte(texteAr is { Length: <= 400 } ? texteAr : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Mentions légales de Tracodex Qarib (script 085) : éditeur, hébergeur, contact des droits, durée du journal du proxy (une ligne ; tout est facultatif).</summary>
    public Task<TableEcran> VitrineMentionsAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_mentions($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Clés (fermées) des mentions légales envoyées à la base : le JSON est fabriqué ici, jamais une chaîne de l'appelant.</summary>
    public static readonly IReadOnlyList<string> ChampsMentions =
    [
        "ed_raison_sociale", "ed_forme_juridique", "ed_adresse", "ed_rc", "ed_nif", "ed_directeur", "ed_telephone", "ed_courriel",
        "heb_nom", "heb_adresse", "heb_telephone", "droits_adresse", "droits_courriel", "journal_jours",
    ];

    /// <summary>
    /// Règle les mentions légales (script 085) : valeurs par clé fermée (une clé absente ou vide = non renseignée) ; les contrôles de forme sont faits
    /// par la base AVANT le code de confirmation ; rend le statut. Une valeur de plus de 400 caractères est envoyée vide-refusée (la base la refuse aussi).
    /// </summary>
    public async Task<string> VitrineMentionsReglerAsync(string empreinteJeton, IReadOnlyDictionary<string, string?> valeurs, string? empreinteCode, CancellationToken ct)
    {
        var json = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var champ in ChampsMentions)
            if (valeurs.TryGetValue(champ, out var v) && v is not null) json[champ] = v.Length <= 400 ? v : new string('x', 401);
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_mentions_regler($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = System.Text.Json.JsonSerializer.Serialize(json), NpgsqlDbType = NpgsqlDbType.Jsonb });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Officines avec leur motif de publication : filtre wilaya (code), nom et motif ; page et taille bornées par la base.</summary>
    public Task<TableEcran> VitrineOfficinesAsync(string empreinteJeton, string? wilaya, string? nom, string? motif, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_officines($1, $2, NULL::integer, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(wilaya is { Length: <= 3 } ? wilaya : null), Texte(nom is { Length: <= 60 } ? nom : null),
             Texte(motif is { Length: <= 30 } ? motif : null), Entier(page), Entier(taille)], ct);

    /// <summary>Exclusion d'une officine avec son motif (3 à 300 caractères, revérifiés par la base) ; rend le statut.</summary>
    public async Task<string> VitrineExclureAsync(string empreinteJeton, Guid officine, string? motif, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_exclure($1, $2, $3, $4)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(motif is { Length: <= 600 } ? motif : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Levée de l'exclusion d'une officine ; rend le statut.</summary>
    public async Task<string> VitrineLeverAsync(string empreinteJeton, Guid officine, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_lever($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Uuid(officine));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Exclusions avec leur motif (état « active », « levee » ou toutes), la plus récente d'abord, paginées (script 083).</summary>
    public Task<TableEcran> VitrineExclusionsAsync(string empreinteJeton, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_exclusions($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Jours fériés d'une année (année absente : l'année d'Algérie), paginés.</summary>
    public Task<TableEcran> VitrineFeriesAsync(string empreinteJeton, int? annee, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_feries($1, $2, $3, $4)",
            [Texte(empreinteJeton), new NpgsqlParameter { Value = annee is { } a ? a : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer }, Entier(page), Entier(taille)], ct);

    /// <summary>Ajout d'un jour férié dans les trois langues (revérifié par la base) ; rend le statut.</summary>
    public async Task<string> VitrineFerieAjouterAsync(string empreinteJeton, DateOnly? jour, string? fr, string? ar, string? en, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_ferie_ajouter($1, $2, $3, $4, $5, $6)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Date(jour));
        cmd.Parameters.Add(Texte(fr is { Length: <= 300 } ? fr : null));
        cmd.Parameters.Add(Texte(ar is { Length: <= 300 } ? ar : null));
        cmd.Parameters.Add(Texte(en is { Length: <= 300 } ? en : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Retrait d'un jour férié ; rend le statut.</summary>
    public async Task<string> VitrineFerieRetirerAsync(string empreinteJeton, DateOnly? jour, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_vitrine_ferie_retirer($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Date(jour));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Versions de la charte de publication (texte exclu), la plus récente d'abord, la version exigée marquée.</summary>
    public Task<TableEcran> VitrineChartesAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_chartes($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Journal des envois à la vitrine (résultat du dernier essai), paginé.</summary>
    public Task<TableEcran> VitrineEnvoisAsync(string empreinteJeton, int page, int taille, CancellationToken ct, FiltreListe? filtre = null) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_envois_filtre($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(filtre?.Resultat), Date(filtre?.Du), Date(filtre?.Au), Entier(page), Entier(taille)], ct);

    /// <summary>Clés publiques de signature, en lecture seule (script 083) ; la clé privée n'est jamais en base.</summary>
    public Task<TableEcran> VitrineClesAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_vitrine_cles($1)", [Texte(empreinteJeton)], ct);

    // ------------------------------------------------------------------ éditeur : Tracodex Qarib « ordonnance et réservation » (scripts centraux 091 et 092, lot C7)
    // Noms de fonctions fixés ici, jamais saisis ; chaque fonction exige la session de l'ÉDITEUR (revérifiée par la base) ; les contrôles de forme
    // passent AVANT le code de confirmation, dont seule l'empreinte part. Jamais de pseudonyme, de produit ni de photo dans ces lectures.

    /// <summary>État de l'étape : interrupteur, cinq cases, délais et seuils, compteurs d'alerte (une ligne).</summary>
    public Task<TableEcran> PatientsEtatAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_etat($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Ouvre ou coupe l'étape (code de confirmation exigé ; l'ouverture exige les cinq cases et la charte) ; rend le statut.</summary>
    public async Task<string> PatientsReglerAsync(string empreinteJeton, bool? active, bool r1, bool r4, bool r7, bool juriste, bool anpdp, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_patient_regler($1, $2, $3, $4, $5, $6, $7, $8)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = active is { } a ? a : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        foreach (var b in new[] { r1, r4, r7, juriste, anpdp }) cmd.Parameters.Add(new NpgsqlParameter { Value = b, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Coupe l'étape avec son motif (« maintenance » : les cinq cases restent ; « conformite » : elles sont effacées), code de confirmation exigé (script 094) ; rend le statut.</summary>
    public async Task<string> PatientsCouperAsync(string empreinteJeton, string? motif, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_patient_couper($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(motif is { Length: <= 20 } ? motif : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>
    /// Délais et seuils : objet JSON à clés fermées (PatientsLibelles.Delais) fabriqué ici. Une valeur illisible (null) part en TEXTE : la base la
    /// refuse avec le statut « format » (jamais ignorée en silence) ; rend le statut.
    /// </summary>
    public async Task<string> PatientsDelaisAsync(string empreinteJeton, IReadOnlyDictionary<string, int?> valeurs, string? empreinteCode, CancellationToken ct)
    {
        var json = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var (cle, v) in valeurs)
            if (PatientsLibelles.Delais.Any(d => d.Cle == cle)) json[cle] = v is { } n ? n : "illisible";
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_patient_delais($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Json(System.Text.Json.JsonSerializer.Serialize(json)));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Versions de la charte Qarib (texte exclu), la plus récente d'abord, la version exigée marquée.</summary>
    public Task<TableEcran> PatientsChartesAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_chartes($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Publie une version de la charte en trois langues (20 à 20 000 caractères chacune, revérifiés par la base) ; rend le statut.</summary>
    public async Task<string> PatientsCharteAsync(string empreinteJeton, string? fr, string? ar, string? en, bool ajouteObligation, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_patient_charte_publier($1, $2, $3, $4, $5, $6)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Texte(fr is { Length: <= 20_000 } ? fr : null));
        cmd.Parameters.Add(Texte(ar is { Length: <= 20_000 } ? ar : null));
        cmd.Parameters.Add(Texte(en is { Length: <= 20_000 } ? en : null));
        cmd.Parameters.Add(new NpgsqlParameter { Value = ajouteObligation, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Signalements (état « ouvert », « confirme », « infirme » ou tous), les ouverts d'abord, paginés.</summary>
    public Task<TableEcran> PatientsSignalementsAsync(string empreinteJeton, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_signalements($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>
    /// Statistiques Tracodex Qarib (script central 100, éditeur seulement) : agrégats par période, wilaya (code et nom) et auteur d'annulation, seuil de 5 officines
    /// appliqué par la base. SQLSTATE 28000 = session absente ou non éditeur ; 22023 = période de plus de 366 jours, regroupement ou wilaya invalide.
    /// Les paramètres ne sont jamais écrits dans un journal.
    /// </summary>
    public async Task<ResultatStatistiquesQarib> PatientsStatistiquesAsync(string empreinteJeton, DateOnly du, DateOnly au, string? wilaya, string grain, CancellationToken ct)
    {
        try
        {
            var t = await LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_statistiques($1, $2, $3, $4, $5)",
                [Texte(empreinteJeton), Date(du), Date(au), Texte(string.IsNullOrEmpty(wilaya) ? null : wilaya), Texte(grain)], ct);
            return new(ResultatStatistiquesQarib.Lu, StatistiquesQaribLues.Depuis(t), null);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InvalidAuthorizationSpecification)
        {
            return new(ResultatStatistiquesQarib.SessionAbsente, null, null);
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InvalidParameterValue)
        {
            return new(ResultatStatistiquesQarib.ParametresInvalides, null, "Période, regroupement ou wilaya refusés par le serveur : vérifiez les valeurs saisies.");
        }
    }

    /// <summary>Décision de l'éditeur sur un signalement ouvert (« confirme » ou « infirme », texte de 3 à 500 caractères) ; rend le statut.</summary>
    public async Task<string> PatientsSignalementDeciderAsync(string empreinteJeton, long signalement, string? decision, string? texte, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_patient_signalement_decider($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(signalement));
        cmd.Parameters.Add(Texte(decision is { Length: <= 20 } ? decision : null));
        cmd.Parameters.Add(Texte(texte is { Length: <= 600 } ? texte : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Recours des patients (état « ouvert », « accepte », « rejete » ou tous), les ouverts d'abord par échéance, paginés.</summary>
    public Task<TableEcran> PatientsRecoursAsync(string empreinteJeton, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_recours($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Décision de l'éditeur sur un recours ouvert (« accepte » ou « rejete », réponse motivée de 3 à 500 caractères) ; rend le statut.</summary>
    public async Task<string> PatientsRecoursDeciderAsync(string empreinteJeton, long recours, string? decision, string? reponse, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_patient_recours_decider($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(recours));
        cmd.Parameters.Add(Texte(decision is { Length: <= 20 } ? decision : null));
        cmd.Parameters.Add(Texte(reponse is { Length: <= 600 } ? reponse : null));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Sanctions (type de la liste fermée ou les trois principales), types et dates seulement, paginées.</summary>
    public Task<TableEcran> PatientsSanctionsAsync(string empreinteJeton, string? type, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_sanctions($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(type), Entier(page), Entier(taille)], ct);

    /// <summary>Journal du relais : nombres par type de message et par état, jamais le contenu.</summary>
    public Task<TableEcran> PatientsRelaisAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_patient_relais($1)", [Texte(empreinteJeton)], ct);

    // ------------------------------------------------------------------ outils
    private async Task<string?> ActionOuverteAsync(string jeton, Guid officine, string sql, string?[] valeurs, CancellationToken ct)
    {
        var table = await LireOuvertAsync(jeton, officine, (sql, valeurs.Select(Texte).ToArray()), ct);
        return table?.Lignes.FirstOrDefault()?[0] as string;
    }

    // ------------------------------------------------------------------ éditeur : service matériel, lot 1 (script central 102)
    // Fournisseurs, catalogue et formules : noms de fonctions fixés ici ; session de l'ÉDITEUR revérifiée par la base ; contrôles de forme AVANT le code
    // de confirmation, dont seule l'empreinte part. Prix d'achat et marges : rendus à l'éditeur seulement.

    /// <summary>Fournisseurs de matériel filtrés (raison sociale, statut, wilaya couverte), page par page.</summary>
    public Task<TableEcran> MaterielFournisseursAsync(string empreinteJeton, string? texte, string? statut, string? wilaya, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_fournisseurs($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(texte), Texte(statut), Texte(wilaya), Entier(page), Entier(taille)], ct);

    /// <summary>Fiche d'un fournisseur (contact professionnel, wilayas couvertes) : une ligne, aucune si le fournisseur est inconnu.</summary>
    public Task<TableEcran> MaterielFournisseurAsync(string empreinteJeton, long fournisseur, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_fournisseur($1, $2)", [Texte(empreinteJeton), Bigint(fournisseur)], ct);

    /// <summary>Notes de suivi d'un fournisseur, les plus récentes d'abord (50 au plus).</summary>
    public Task<TableEcran> MaterielFournisseurNotesAsync(string empreinteJeton, long fournisseur, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_fournisseur_notes($1, $2)", [Texte(empreinteJeton), Bigint(fournisseur)], ct);

    /// <summary>Tous les fournisseurs (liste déroulante de la fiche d'un article et filtre du catalogue).</summary>
    public Task<TableEcran> MaterielFournisseursChoixAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_fournisseurs_choix($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Création (fournisseur null) ou modification d'un fournisseur et de ses wilayas couvertes (code de confirmation) ; statut et n° du fournisseur.</summary>
    public async Task<(string Statut, long? Fournisseur)> MaterielFournisseurEnregistrerAsync(string empreinteJeton, long? fournisseur, string? raisonSociale, string? contactNom,
        string? contactFonction, string? contactTelephone, string? contactEmail, int? delaiJours, bool montage, string? modeVente, string? statut,
        IReadOnlyCollection<string> wilayas, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, fournisseur FROM cloud_ecran_materiel_fournisseur_enregistrer($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(BigintNul(fournisseur));
        cmd.Parameters.Add(Texte(Borne(raisonSociale, 200)));
        cmd.Parameters.Add(Texte(Borne(contactNom, 200)));
        cmd.Parameters.Add(Texte(Borne(contactFonction, 200)));
        cmd.Parameters.Add(Texte(Borne(contactTelephone, 40)));
        cmd.Parameters.Add(Texte(Borne(contactEmail, 300)));
        cmd.Parameters.Add(EntierNul(delaiJours));
        cmd.Parameters.Add(Booleen(montage));
        cmd.Parameters.Add(Texte(Borne(modeVente, 30)));
        cmd.Parameters.Add(Texte(Borne(statut, 30)));
        cmd.Parameters.Add(new NpgsqlParameter { Value = wilayas.Take(100).Select(w => w.Length <= 4 ? w : w[..4]).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Note de suivi ajoutée à un fournisseur (ajout seul, sans code de confirmation) ; rend le statut.</summary>
    public async Task<string> MaterielFournisseurNoterAsync(string empreinteJeton, long fournisseur, string? texte, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_materiel_fournisseur_noter($1, $2, $3)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(fournisseur));
        cmd.Parameters.Add(Texte(Borne(texte, 600)));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Catalogue du matériel filtré (marque ou modèle, type, fournisseur, état), page par page ; prix de vente calculé par la base.</summary>
    public Task<TableEcran> MaterielArticlesAsync(string empreinteJeton, string? texte, string? type, long? fournisseur, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_articles($1, $2, $3, $4, $5, $6, $7)",
            [Texte(empreinteJeton), Texte(texte), Texte(type), BigintNul(fournisseur), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Articles actifs proposés dans une formule : désignation et prix de vente, sans prix d'achat ni marge.</summary>
    public Task<TableEcran> MaterielArticlesChoixAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_articles_choix($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Référentiel du matériel (script 104) : modèles d'un type avec leur marque (id, marque, modele, origine), triés par marque.</summary>
    public Task<TableEcran> MatRefModelesAsync(string empreinteJeton, string? type, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matref_modeles($1, $2)", [Texte(empreinteJeton), Texte(type)], ct);

    /// <summary>Référentiel du matériel (script 104) : toutes les marques (id, marque).</summary>
    public Task<TableEcran> MatRefMarquesAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matref_marques($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Création (article null) ou modification d'un article du catalogue (code de confirmation) ; une valeur illisible part en null : la base
    /// la refuse avec le statut du champ. Statut et n° de l'article.</summary>
    public async Task<(string Statut, long? Article)> MaterielArticleEnregistrerAsync(string empreinteJeton, long? article, string? type, string? marque, string? modele,
        long? fournisseur, decimal? prixAchat, string? margeType, decimal? margeValeur, int? garantieMois, DateOnly? essayeLe, bool actif, string? empreinteCode,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, article FROM cloud_ecran_materiel_article_enregistrer($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(BigintNul(article));
        cmd.Parameters.Add(Texte(Borne(type, 40)));
        cmd.Parameters.Add(Texte(Borne(marque, 120)));
        cmd.Parameters.Add(Texte(Borne(modele, 160)));
        cmd.Parameters.Add(BigintNul(fournisseur));
        cmd.Parameters.Add(Numerique(prixAchat));
        cmd.Parameters.Add(Texte(Borne(margeType, 20)));
        cmd.Parameters.Add(Numerique(margeValeur));
        cmd.Parameters.Add(EntierNul(garantieMois));
        cmd.Parameters.Add(Date(essayeLe));
        cmd.Parameters.Add(Booleen(actif));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Formules de matériel (type facultatif), page par page, avec le nombre d'articles et les totaux d'achat et de vente.</summary>
    public Task<TableEcran> MaterielFormulesAsync(string empreinteJeton, string? type, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_formules($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(type), Entier(page), Entier(taille)], ct);

    /// <summary>Lignes d'une formule : article, quantité, prix de vente unitaire et de la ligne.</summary>
    public Task<TableEcran> MaterielFormuleLignesAsync(string empreinteJeton, long formule, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_materiel_formule_lignes($1, $2)", [Texte(empreinteJeton), Bigint(formule)], ct);

    /// <summary>Création (formule null) ou modification d'une formule (code de confirmation) ; statut et n° de la formule.</summary>
    public async Task<(string Statut, long? Formule)> MaterielFormuleEnregistrerAsync(string empreinteJeton, long? formule, string? type, string? libelle, bool active,
        string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, formule FROM cloud_ecran_materiel_formule_enregistrer($1, $2, $3, $4, $5, $6)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(BigintNul(formule));
        cmd.Parameters.Add(Texte(Borne(type, 30)));
        cmd.Parameters.Add(Texte(Borne(libelle, 160)));
        cmd.Parameters.Add(Booleen(active));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Ligne d'une formule : quantité de 1 à 20, 0 pour la retirer (code de confirmation) ; une quantité illisible part en null (statut « quantite »).</summary>
    public async Task<string> MaterielFormuleLigneAsync(string empreinteJeton, long formule, long article, int? quantite, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_materiel_formule_ligne($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(Bigint(formule));
        cmd.Parameters.Add(Bigint(article));
        cmd.Parameters.Add(EntierNul(quantite));
        cmd.Parameters.Add(Texte(empreinteCode));
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // ---- Service matériel, lot 2 (script central 103) : commandes des officines ----

    /// <summary>Devis et commandes de matériel (texte : numéro ou officine ; étape ; mode), page par page, avec leurs totaux.</summary>
    public Task<TableEcran> MatCommandesAsync(string empreinteJeton, string? texte, string? etape, string? mode, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matcommande_liste($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(texte), Texte(etape), Texte(mode), Entier(page), Entier(taille)], ct);

    /// <summary>Fiche d'une commande : étape, dates, règlement, installation, totaux (une ligne, ou aucune si elle n'existe pas).</summary>
    public Task<TableEcran> MatCommandeAsync(string empreinteJeton, long commande, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matcommande_fiche($1, $2)", [Texte(empreinteJeton), Bigint(commande)], ct);

    /// <summary>Lignes d'une commande : prix copiés à l'ajout, prix de vente calculé.</summary>
    public Task<TableEcran> MatCommandeLignesAsync(string empreinteJeton, long commande, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matcommande_lignes($1, $2)", [Texte(empreinteJeton), Bigint(commande)], ct);

    /// <summary>Pièces suivies d'une commande (référence, date, montant ; reversement dû ou reçu).</summary>
    public Task<TableEcran> MatCommandePiecesAsync(string empreinteJeton, long commande, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matcommande_pieces($1, $2)", [Texte(empreinteJeton), Bigint(commande)], ct);

    /// <summary>Officines proposées à la création d'un devis : non résiliées, filtrées par leur libellé (20 au plus ; rien sans texte).</summary>
    public Task<TableEcran> MatCommandeOfficinesAsync(string empreinteJeton, string? texte, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matcommande_officines($1, $2)", [Texte(empreinteJeton), Texte(texte)], ct);

    /// <summary>Création d'un devis (code de confirmation) ; statut et n° interne de la commande.</summary>
    public async Task<(string Statut, long? Commande)> MatCommandeCreerAsync(string empreinteJeton, Guid? officine, string? mode, DateOnly? valideJusquAu,
        string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, commande FROM cloud_ecran_matcommande_creer($1, $2, $3, $4, $5)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(Texte(Borne(mode, 30)));
        cmd.Parameters.Add(Date(valideJusquAu));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Mode de vente et validité d'un devis pas encore accepté (code de confirmation).</summary>
    public Task<string> MatCommandeEnteteAsync(string empreinteJeton, long commande, string? mode, DateOnly? valideJusquAu, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_entete($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Bigint(commande), Texte(Borne(mode, 30)), Date(valideJusquAu), Texte(empreinteCode)], ct);

    /// <summary>Ligne d'un devis : ajout, quantité, marge (absente : celle du catalogue à l'ajout, inchangée ensuite), 0 pour retirer (code de confirmation).</summary>
    public Task<string> MatCommandeLigneAsync(string empreinteJeton, long commande, long article, int? quantite, string? margeType, decimal? margeValeur,
        string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_ligne($1, $2, $3, $4, $5, $6, $7)",
            [Texte(empreinteJeton), Bigint(commande), Bigint(article), EntierNul(quantite), Texte(Borne(margeType, 30)), Numerique(margeValeur), Texte(empreinteCode)], ct);

    /// <summary>Formule dépliée dans un devis : une ligne par article (code de confirmation).</summary>
    public Task<string> MatCommandeFormuleAsync(string empreinteJeton, long commande, long formule, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_formule($1, $2, $3, $4)", [Texte(empreinteJeton), Bigint(commande), Bigint(formule), Texte(empreinteCode)], ct);

    /// <summary>Installation : qui monte et date prévue (code de confirmation).</summary>
    public Task<string> MatCommandeInstallationAsync(string empreinteJeton, long commande, string? monteur, DateOnly? prevueLe, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_installation($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Bigint(commande), Texte(Borne(monteur, 30)), Date(prevueLe), Texte(empreinteCode)], ct);

    /// <summary>Passage à l'étape suivante, en ordre strict, avec sa date ; mode de règlement pour l'étape « paye » (code de confirmation).</summary>
    public Task<string> MatCommandeAvancerAsync(string empreinteJeton, long commande, string? etape, DateOnly? date, string? reglement, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_avancer($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Bigint(commande), Texte(Borne(etape, 30)), Date(date), Texte(Borne(reglement, 30)), Texte(empreinteCode)], ct);

    /// <summary>Annulation d'une commande avant sa livraison, avec son motif (code de confirmation).</summary>
    public Task<string> MatCommandeAnnulerAsync(string empreinteJeton, long commande, string? motif, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_annuler($1, $2, $3, $4)", [Texte(empreinteJeton), Bigint(commande), Texte(Borne(motif, 600)), Texte(empreinteCode)], ct);

    /// <summary>Pièce suivie : ajout (pièce null) ou correction (code de confirmation).</summary>
    public Task<string> MatCommandePieceAsync(string empreinteJeton, long commande, long? piece, string? type, string? numero, DateOnly? date, decimal? montant, string? etat,
        string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matcommande_piece($1, $2, $3, $4, $5, $6, $7, $8, $9)",
            [Texte(empreinteJeton), Bigint(commande), BigintNul(piece), Texte(Borne(type, 30)), Texte(Borne(numero, 120)), Date(date), Numerique(montant), Texte(Borne(etat, 30)),
             Texte(empreinteCode)], ct);

    // ---- Script central 105 : service matériel, lot 3 (parc installé et garanties), éditeur seulement ----

    /// <summary>Parc installé : liste filtrée (texte, type, état, garantie « 30j » ou « echue ») et paginée.</summary>
    public Task<TableEcran> MatParcAsync(string empreinteJeton, string? texte, string? type, string? etat, string? garantie, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matparc_liste($1, $2, $3, $4, $5, $6, $7)",
            [Texte(empreinteJeton), Texte(Borne(texte, 60)), Texte(Borne(type, 30)), Texte(Borne(etat, 30)), Texte(Borne(garantie, 10)), Entier(page), Entier(taille)], ct);

    /// <summary>Nombre de matériels non retirés dont une garantie finit dans les 30 jours.</summary>
    public async Task<long> MatParcAlerteAsync(string empreinteJeton, CancellationToken ct)
    {
        var t = await LireAsync(null, null, "SELECT * FROM cloud_ecran_matparc_alerte($1)", [Texte(empreinteJeton)], ct);
        return t.Lignes.Count == 0 ? 0 : t.Valeur(t.Lignes[0], "garanties_30j") is long n ? n : 0;
    }

    /// <summary>Fiche d'un matériel posé (journalisée).</summary>
    public Task<TableEcran> MatParcFicheAsync(string empreinteJeton, long parc, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matparc_fiche($1, $2)", [Texte(empreinteJeton), Bigint(parc)], ct);

    /// <summary>Lignes des commandes livrées ou installées pas encore toutes posées (lot 2).</summary>
    public Task<TableEcran> MatParcAPoserAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matparc_a_poser($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Création (parc null) ou modification d'un matériel posé (code de confirmation) ; statut et n° du matériel.</summary>
    public async Task<(string Statut, long? Parc)> MatParcEnregistrerAsync(string empreinteJeton, long? parc, Guid? officine, string? emplacement, long? modele,
        string? numeroSerie, DateOnly? poseLe, string? garant, int? garantiePharmacienMois, long? fournisseur, int? garantieFournisseurMois, long? article,
        long? commande, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, id FROM cloud_ecran_matparc_enregistrer($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(BigintNul(parc));
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)officine ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        cmd.Parameters.Add(Texte(Borne(emplacement, 120)));
        cmd.Parameters.Add(BigintNul(modele));
        cmd.Parameters.Add(Texte(Borne(numeroSerie, 120)));
        cmd.Parameters.Add(Date(poseLe));
        cmd.Parameters.Add(Texte(Borne(garant, 30)));
        cmd.Parameters.Add(EntierNul(garantiePharmacienMois));
        cmd.Parameters.Add(BigintNul(fournisseur));
        cmd.Parameters.Add(EntierNul(garantieFournisseurMois));
        cmd.Parameters.Add(BigintNul(article));
        cmd.Parameters.Add(BigintNul(commande));
        cmd.Parameters.Add(Texte(empreinteCode));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Fiche de mise en service : date, technicien, essais faits (liste fermée), accord du pharmacien, note (code de confirmation).</summary>
    public Task<string> MatParcServiceAsync(string empreinteJeton, long parc, DateOnly? le, string? technicien, string[] essais, bool accord, string? note,
        string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matparc_service($1, $2, $3, $4, $5, $6, $7, $8)",
            [Texte(empreinteJeton), Bigint(parc), Date(le), Texte(Borne(technicien, 160)),
             new NpgsqlParameter { Value = essais.Take(20).Select(e => Borne(e, 30)!).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text },
             Booleen(accord), Texte(Borne(note, 600)), Texte(empreinteCode)], ct);

    /// <summary>État d'un matériel posé : en service, en panne, retiré avec sa date (définitif) (code de confirmation).</summary>
    public Task<string> MatParcEtatAsync(string empreinteJeton, long parc, string? etat, DateOnly? retireLe, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matparc_etat($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Bigint(parc), Texte(Borne(etat, 30)), Date(retireLe), Texte(empreinteCode)], ct);

    // ---- Service matériel, lot 4 (script central 107) : droit « voit les prix d'achat et marges » par compte éditeur ----

    /// <summary>L'éditeur connecté voit-il les prix d'achat et marges ?</summary>
    public async Task<bool> PrixAchatVoitAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_prixachat_voit($1)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    /// <summary>Rôle et droit d'un compte (écran « Comptes ») ; null si le compte est inconnu.</summary>
    public async Task<(string Role, bool Voit)?> PrixAchatLireAsync(string empreinteJeton, Guid compte, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT role, voit_prix_achat FROM cloud_ecran_prixachat_lire($1, $2)");
        cmd.Parameters.AddRange(new[] { Texte(empreinteJeton), Uuid(compte) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetString(0), r.GetBoolean(1)) : null;
    }

    /// <summary>Donne ou retire le droit à un compte éditeur (code de confirmation).</summary>
    public Task<string> PrixAchatReglerAsync(string empreinteJeton, Guid compte, bool voit, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_prixachat_regler($1, $2, $3, $4)", [Texte(empreinteJeton), Uuid(compte), Booleen(voit), Texte(empreinteCode)], ct);

    // ---- Service matériel, lot 4 (script central 106) : interventions (éditeur) et écran du technicien ----

    private static NpgsqlParameter UuidNul(Guid? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid };
    private static NpgsqlParameter Essais(string[] essais) =>
        new() { Value = essais.Take(20).Select(e => Borne(e, 30)!).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text };

    /// <summary>Interventions filtrées (texte, statut ou « en_cours », nature, officine, matériel du parc) et paginées.</summary>
    public Task<TableEcran> MatInterAsync(string empreinteJeton, string? texte, string? statut, string? nature, Guid? officine, long? parc, int page, int taille,
        CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matinter_liste($1, $2, $3, $4, $5, $6, $7, $8)",
            [Texte(empreinteJeton), Texte(Borne(texte, 60)), Texte(Borne(statut, 30)), Texte(Borne(nature, 30)), UuidNul(officine), BigintNul(parc), Entier(page),
             Entier(taille)], ct);

    /// <summary>Fiche d'une intervention (journalisée).</summary>
    public Task<TableEcran> MatInterFicheAsync(string empreinteJeton, long intervention, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matinter_fiche($1, $2)", [Texte(empreinteJeton), Bigint(intervention)], ct);

    /// <summary>Historique d'une intervention.</summary>
    public Task<TableEcran> MatInterSuiviAsync(string empreinteJeton, long intervention, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matinter_suivi($1, $2)", [Texte(empreinteJeton), Bigint(intervention)], ct);

    /// <summary>Comptes techniciens actifs (affectation) avec leur engagement de confidentialité : version en vigueur, version acceptée, date, à jour (script 132).</summary>
    public Task<TableEcran> MatInterTechniciensAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_engagement_techniciens($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Matériel non retiré d'une officine (matériel concerné, nouvel ordinateur).</summary>
    public Task<TableEcran> MatInterParcOfficineAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matinter_parc_officine($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Ouverture d'une intervention (code de confirmation) ; statut et n° de l'intervention.</summary>
    public async Task<(string Statut, long? Intervention)> MatInterOuvrirAsync(string empreinteJeton, Guid? officine, long? parc, string? nature, string? description,
        string? contact, string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, id FROM cloud_ecran_matinter_ouvrir($1, $2, $3, $4, $5, $6, $7)");
        cmd.Parameters.AddRange(new[] { Texte(empreinteJeton), UuidNul(officine), BigintNul(parc), Texte(Borne(nature, 30)), Texte(Borne(description, 1000)),
            Texte(Borne(contact, 240)), Texte(empreinteCode) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Affectation à un technicien, ou prise en charge par l'éditeur (technicien null) (code de confirmation).</summary>
    public Task<string> MatInterAffecterAsync(string empreinteJeton, long intervention, Guid? technicien, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matinter_affecter($1, $2, $3, $4)",
            [Texte(empreinteJeton), Bigint(intervention), UuidNul(technicien), Texte(empreinteCode)], ct);

    /// <summary>Renvoi au fournisseur (code de confirmation) ; hors garantie : permis, signalé.</summary>
    public async Task<(string Statut, bool HorsGarantie)> MatInterRenvoyerAsync(string empreinteJeton, long intervention, string? note, string? empreinteCode,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, hors_garantie FROM cloud_ecran_matinter_renvoyer($1, $2, $3, $4)");
        cmd.Parameters.AddRange(new[] { Texte(empreinteJeton), Bigint(intervention), Texte(Borne(note, 600)), Texte(empreinteCode) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), !r.IsDBNull(1) && r.GetBoolean(1));
    }

    /// <summary>Retour du fournisseur (code de confirmation).</summary>
    public Task<string> MatInterRetourAsync(string empreinteJeton, long intervention, string? note, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matinter_retour($1, $2, $3, $4)",
            [Texte(empreinteJeton), Bigint(intervention), Texte(Borne(note, 600)), Texte(empreinteCode)], ct);

    /// <summary>Rapport rempli par l'éditeur (code de confirmation).</summary>
    public Task<string> MatInterRapportAsync(string empreinteJeton, long intervention, RapportIntervention rapport, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matinter_rapport($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)",
            [Texte(empreinteJeton), Bigint(intervention), Texte(Borne(rapport.Constat, 1000)), Texte(Borne(rapport.Travail, 1000)), Texte(Borne(rapport.Piece, 240)),
             EntierNul(rapport.DureeMinutes), Essais(rapport.Essais), Booleen(rapport.Fini), Booleen(rapport.Installes), Booleen(rapport.Retires),
             Texte(empreinteCode)], ct);

    /// <summary>Nouvel ordinateur d'un remplacement (null pour l'enlever) (code de confirmation).</summary>
    public Task<string> MatInterNouveauPosteAsync(string empreinteJeton, long intervention, long? nouveau, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matinter_nouveau_poste($1, $2, $3, $4)",
            [Texte(empreinteJeton), Bigint(intervention), BigintNul(nouveau), Texte(empreinteCode)], ct);

    /// <summary>Fin de l'intervention, contrôles compris (code de confirmation).</summary>
    public Task<string> MatInterTerminerAsync(string empreinteJeton, long intervention, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matinter_terminer($1, $2, $3)", [Texte(empreinteJeton), Bigint(intervention), Texte(empreinteCode)], ct);

    /// <summary>Annulation avec motif (code de confirmation).</summary>
    public Task<string> MatInterAnnulerAsync(string empreinteJeton, long intervention, string? motif, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matinter_annuler($1, $2, $3, $4)",
            [Texte(empreinteJeton), Bigint(intervention), Texte(Borne(motif, 600)), Texte(empreinteCode)], ct);

    // ---- Service matériel, lot 5 (script central 108) : demandes de devis et pannes signalées depuis le poste des officines (éditeur) ----

    /// <summary>Nombre de demandes de devis à traiter et de pannes signalées par les officines encore à affecter.</summary>
    public async Task<(long Demandes, long Pannes)> MatDemandeAlerteAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT demandes_nouvelles, pannes_a_affecter FROM cloud_ecran_matdemande_alerte($1)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetInt64(0), r.GetInt64(1)) : (0, 0);
    }

    /// <summary>Demandes de devis des officines filtrées (n° ou officine, statut) et paginées.</summary>
    public Task<TableEcran> MatDemandesAsync(string empreinteJeton, string? texte, string? statut, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matdemande_liste($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(Borne(texte, 60)), Texte(Borne(statut, 30)), Entier(page), Entier(taille)], ct);

    /// <summary>Lignes d'une demande (formules et matériel choisis, prix indicatif, encore proposés ou non) ; lecture journalisée.</summary>
    public Task<TableEcran> MatDemandeLignesAsync(string empreinteJeton, long demande, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matdemande_lignes($1, $2)", [Texte(empreinteJeton), Bigint(demande)], ct);

    /// <summary>Pannes signalées depuis le poste des officines (statut, ou « en_cours ») et paginées.</summary>
    public Task<TableEcran> MatDemandePannesAsync(string empreinteJeton, string? statut, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_matdemande_pannes($1, $2, $3, $4)",
            [Texte(empreinteJeton), Texte(Borne(statut, 30)), Entier(page), Entier(taille)], ct);

    /// <summary>Devis brouillon créé depuis une demande (formules dépliées) (code de confirmation) ; statut et n° interne du devis.</summary>
    public async Task<(string Statut, long? Commande)> MatDemandeDevisAsync(string empreinteJeton, long demande, string? mode, DateOnly? valideJusquAu,
        string? empreinteCode, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, commande FROM cloud_ecran_matdemande_devis($1, $2, $3, $4, $5)");
        cmd.Parameters.AddRange(new[] { Texte(empreinteJeton), Bigint(demande), Texte(Borne(mode, 30)),
            new NpgsqlParameter { Value = (object?)valideJusquAu ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date }, Texte(empreinteCode) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
    }

    /// <summary>Demande classée sans suite, motif communiqué à l'officine (code de confirmation).</summary>
    public Task<string> MatDemandeClasserAsync(string empreinteJeton, long demande, string? motif, string? empreinteCode, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_matdemande_classer($1, $2, $3, $4)",
            [Texte(empreinteJeton), Bigint(demande), Texte(Borne(motif, 600)), Texte(empreinteCode)], ct);

    /// <summary>Interventions du technicien connecté : en cours (par défaut) ou finies (« terminee »).</summary>
    public Task<TableEcran> TechInterAsync(string empreinteJeton, string? statut, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_techinter_liste($1, $2, $3, $4)",
            [Texte(empreinteJeton), Texte(Borne(statut, 30)), Entier(page), Entier(taille)], ct);

    /// <summary>Fiche d'une intervention du technicien connecté (aucune ligne si elle n'est pas à lui).</summary>
    public Task<TableEcran> TechInterFicheAsync(string empreinteJeton, long intervention, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_techinter_fiche($1, $2)", [Texte(empreinteJeton), Bigint(intervention)], ct);

    /// <summary>Rapport du technicien connecté (sans code de confirmation : la session a déjà le second facteur).</summary>
    public Task<string> TechInterRapportAsync(string empreinteJeton, long intervention, RapportIntervention rapport, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_techinter_rapport($1, $2, $3, $4, $5, $6, $7, $8, $9, $10)",
            [Texte(empreinteJeton), Bigint(intervention), Texte(Borne(rapport.Constat, 1000)), Texte(Borne(rapport.Travail, 1000)), Texte(Borne(rapport.Piece, 240)),
             EntierNul(rapport.DureeMinutes), Essais(rapport.Essais), Booleen(rapport.Fini), Booleen(rapport.Installes), Booleen(rapport.Retires)], ct);

    // ------------------------------------------------------------------ engagement de confidentialité du technicien (script central 132)
    /// <summary>
    /// État de l'engagement du technicien connecté : version en vigueur (n°, publication, empreinte du gabarit), nom du compte, à jour ou non,
    /// dernière acceptation (version, date, empreinte, société, texte exact). Une ligne.
    /// </summary>
    public Task<TableEcran> TechEngagementEtatAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_techengagement_etat($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Texte exact à accepter (gabarit de la version en vigueur rempli : nom du compte, société saisie) et son empreinte SHA-256 ; statut « ok », « societe », « deja » ou « aucune ».</summary>
    public async Task<(string Statut, int? Version, string? Texte, string? Empreinte)> TechEngagementTexteAsync(string empreinteJeton, string? societe, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, version, texte, empreinte FROM cloud_ecran_techengagement_texte($1, $2)");
        cmd.Parameters.AddRange(new[] { Texte(empreinteJeton), Texte(Borne(societe, 240)) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3));
    }

    /// <summary>
    /// Acceptation : la base recalcule le texte exact et son empreinte, et refuse si la version ou l'empreinte renvoyées diffèrent (« version »,
    /// « texte_change ») ; statuts : ok, version, deja, societe, texte_change. L'adresse du client (null si inconnue) est gardée avec l'acceptation.
    /// </summary>
    public Task<string> TechEngagementAccepterAsync(string empreinteJeton, int? version, string? societe, string? empreinte, string? adresse, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_techengagement_accepter($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), EntierNul(version), Texte(Borne(societe, 240)), Texte(Borne(empreinte, 80)), Texte(Borne(adresse, 60))], ct);

    // ------------------------------------------------------------------ rappel de la nomenclature nationale (script central 133), éditeur
    /// <summary>Nomenclature du mois courant (fuseau d'Alger) : mois, déposée ou non, dernier dépôt, courriel de rappel du mois s'il est parti. Une ligne.</summary>
    public Task<TableEcran> NomenclatureRappelAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_nomenclature_rappel($1)", [Texte(empreinteJeton)], ct);

    // ------------------------------------------------------------------ version légère (scripts centraux 110 et 111), éditeur
    /// <summary>Officine légère ET compte de son titulaire (droit « consulter » seulement), créés après vérification : statut, n° d'officine et de compte.</summary>
    public async Task<(string Statut, Guid? Officine, Guid? Compte)> LegereCreerAsync(string empreinteJeton, string? empreinteCode, NouvelleLegere n, string empreinteMotDePasse,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, officine, compte FROM cloud_ecran_legere_creer($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] {Texte(empreinteJeton), Texte(empreinteCode), Texte(Borne(n.Motif, 400)), Texte(Borne(n.Agrement, 60)), Booleen(n.RappelFait),
            Texte(Borne(n.Nom, 220)), Texte(Borne(n.Adresse, 320)), Texte(Borne(n.Telephone, 40)), Texte(Borne(n.Wilaya, 4)), EntierNul(n.Commune),
            Texte(Borne(n.Identifiant, 80)), Texte(Borne(n.NomTitulaire, 140)), Texte(Borne(n.TelephoneTitulaire, 40)), Texte(Borne(n.EmailTitulaire, 300)),
            Texte(empreinteMotDePasse)});
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetGuid(2));
    }

    /// <summary>Officines légères (filtres : nom ou agrément, état, wilaya), paginées.</summary>
    public Task<TableEcran> LegereListeAsync(string empreinteJeton, string? texte, string? etat, string? wilaya, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_liste($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(texte), Texte(etat), Texte(wilaya), Entier(page), Entier(taille)], ct);

    /// <summary>Fiche d'une officine légère (contact du titulaire masqué, script 111) : une ligne, aucune si l'officine n'est pas légère.</summary>
    public Task<TableEcran> LegereFicheAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_fiche($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    public Task<string> LegereModifierAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? motif, string? nom, string? adresse, string? telephone,
        string? wilaya, int? commune, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_legere_modifier($1, $2, $3, $4, $5, $6, $7, $8, $9)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(Borne(motif, 400)), Texte(Borne(nom, 220)), Texte(Borne(adresse, 320)),
             Texte(Borne(telephone, 40)), Texte(Borne(wilaya, 4)), EntierNul(commune)], ct);

    public Task<string> LegereEtatAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? etat, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_legere_etat($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(Borne(etat, 20)), Texte(Borne(motif, 400))], ct);

    /// <summary>N° d'agrément d'une officine, légère ou équipée.</summary>
    public Task<string> OfficineAgrementAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? agrement, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_officine_agrement($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(Borne(agrement, 60)), Texte(Borne(motif, 400))], ct);

    /// <summary>Interrupteurs : généraux (officine null) ou ceux d'une officine légère, avec l'état général à côté.</summary>
    public Task<TableEcran> LegereServicesAsync(string empreinteJeton, Guid? officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_services($1, $2)", [Texte(empreinteJeton), UuidNul(officine)], ct);

    /// <summary>Régler un interrupteur (général si officine est null).</summary>
    public Task<string> LegereServiceReglerAsync(string empreinteJeton, string? empreinteCode, Guid? officine, string? service, bool? ouvert, string? motif,
        CancellationToken ct) =>
        StatutAsync("SELECT statut FROM cloud_ecran_legere_service_regler($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(empreinteCode), UuidNul(officine), Texte(Borne(service, 40)),
             new NpgsqlParameter { Value = (object?)ouvert ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean }, Texte(Borne(motif, 400))], ct);

    /// <summary>Type (equipee, legere) de chaque officine demandée : toutes pour l'éditeur, les siennes pour un titulaire.</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> OfficinesTypesAsync(string empreinteJeton, IReadOnlyCollection<Guid> officines, CancellationToken ct)
    {
        if (officines.Count == 0) return new Dictionary<Guid, string>();
        await using var cmd = db.CreateCommand("SELECT id, type FROM cloud_ecran_officines_types($1, $2)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        cmd.Parameters.Add(new NpgsqlParameter { Value = officines.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var types = new Dictionary<Guid, string>();
        while (await r.ReadAsync(ct)) types[r.GetGuid(0)] = r.GetString(1);
        return types;
    }

    /// <summary>Type et n° d'agrément d'une officine (éditeur, script 111) ; null si l'officine est inconnue.</summary>
    public async Task<(string Type, string? Agrement)?> OfficineIdentiteAsync(string empreinteJeton, Guid officine, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT type, agrement FROM cloud_ecran_officine_identite($1, $2)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] {Texte(empreinteJeton), Uuid(officine)});
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1)) : null;
    }

    /// <summary>Communes d'une wilaya (script 111), triées par nom : id et nom ; aucune si la wilaya est inconnue.</summary>
    public async Task<IReadOnlyList<(int Id, string Nom)>> CommunesAsync(string empreinteJeton, string? wilaya, CancellationToken ct)
    {
        if (wilaya is null) return [];
        await using var cmd = db.CreateCommand("SELECT commune_id, commune_nom FROM cloud_ecran_communes($1, $2)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] {Texte(empreinteJeton), Texte(wilaya)});
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var communes = new List<(int, string)>();
        while (await r.ReadAsync(ct)) communes.Add((r.GetInt32(0), r.GetString(1)));
        return communes;
    }

    // ---- Version légère, sous-lot 1c (scripts centraux 110 et 112) : écrans du titulaire et courriels de changement ----

    /// <summary>État (active, suspendue, resiliee) de chacune des officines légères du titulaire (rattachement non retiré).</summary>
    public async Task<IReadOnlyDictionary<Guid, string>> TitulaireLegereEtatsAsync(string empreinteJeton, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT id, etat FROM cloud_ecran_titulaire_legere_etats($1)");
        cmd.Parameters.Add(Texte(empreinteJeton));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var etats = new Dictionary<Guid, string>();
        while (await r.ReadAsync(ct)) etats[r.GetGuid(0)] = r.GetString(1);
        return etats;
    }

    /// <summary>Fiche de SON officine légère (droit « consulter », lecture notée au journal des accès) ; aucune ligne sans accès.</summary>
    public Task<TableEcran> TitulaireLegereAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Services de son officine légère et leur état pour le titulaire (ouvert, suspendu, a_venir).</summary>
    public Task<TableEcran> TitulaireLegereServicesAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_services($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    // ---- H2-1 (script central 121) : mises en relation d'une officine légère avec des officines équipées ----

    /// <summary>Mises en relation de son officine légère (demandes à accepter d'abord), filtre d'état côté base ; vide si le service « echanges » est fermé.</summary>
    public Task<TableEcran> TitulaireLegereRelationsAsync(string empreinteJeton, Guid officine, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_relations($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Uuid(officine), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Accepter (code « relation ») ou refuser (sans code) une demande de mise en relation.</summary>
    public Task<string> TitulaireLegereRelationRepondreAsync(string empreinteJeton, string? empreinteCode, Guid officine, Guid relation, bool? accepte,
        CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_relation_repondre($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Uuid(relation),
             new NpgsqlParameter { Value = (object?)accepte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean }], ct);

    /// <summary>Retirer une mise en relation acceptée (code « relation ») ; les demandes ouvertes entre les deux officines sont annulées.</summary>
    public Task<string> TitulaireLegereRelationRetirerAsync(string empreinteJeton, string? empreinteCode, Guid officine, Guid relation, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_relation_retirer($1, $2, $3, $4)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Uuid(relation)], ct);

    /// <summary>Script 122 (H2-2) : demandes reçues par SON officine légère (filtre d'état, paginées ; vide si le service « echanges » est fermé).</summary>
    public Task<TableEcran> TitulaireLegereDemandesAsync(string empreinteJeton, Guid officine, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_demandes($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Uuid(officine), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Script 122 (H2-2) : accepter (boîtes accordées par rang) ou refuser (raison de la liste fixe, texte pour « autre ») ; sans code (Q2).</summary>
    public Task<string> TitulaireLegereDemandeRepondreAsync(string empreinteJeton, Guid officine, Guid demande, bool? accepte, string? raison, string? autre,
        string? quantitesJson, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_demande_repondre($1, $2, $3, $4, $5, $6, $7)",
            [Texte(empreinteJeton), Uuid(officine), Uuid(demande),
             new NpgsqlParameter { Value = (object?)accepte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean },
             Texte(Borne(raison, 20)), Texte(Borne(autre, 400)),
             new NpgsqlParameter { Value = (object?)quantitesJson ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb }], ct);

    /// <summary>Script 122 (H2-2) : nombre de demandes à traiter ; null si la session n'est pas celle d'un titulaire de l'officine. Ne prolonge
    /// pas la session et n'écrit rien (appelé hors du contrôle d'accès, qui, lui, prolonge la session).</summary>
    public async Task<int?> TitulaireLegereDemandesCompteurAsync(string empreinteJeton, Guid officine, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_titulaire_legere_demandes_compteur($1, $2)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Uuid(officine) });
        return await cmd.ExecuteScalarAsync(ct) is int n ? n : null;
    }

    /// <summary>Script 123 (H2-3) : remise d'une demande acceptée (lots, péremptions, prix par boîte) ; code de l'action « echange ».</summary>
    public Task<string> TitulaireLegereDemandeRemettreAsync(string empreinteJeton, string? empreinteCode, Guid officine, Guid demande, string? lotsJson,
        string? prixJson, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_demande_remettre($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Uuid(demande),
             new NpgsqlParameter { Value = (object?)lotsJson ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb },
             new NpgsqlParameter { Value = (object?)prixJson ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb }], ct);

    /// <summary>Script 123 (H2-3) : registre des échanges de SON officine légère (filtres confrère, sens, période ; paginé ; solde après chaque ligne).</summary>
    public Task<TableEcran> TitulaireLegereEchangesAsync(string empreinteJeton, Guid officine, Guid? confrere, string? sens, DateOnly? du, DateOnly? au,
        int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_echanges($1, $2, $3, $4, $5, $6, $7, $8)",
            [Texte(empreinteJeton), Uuid(officine), UuidNul(confrere), Texte(sens is "donne" or "recu" or "reglement" ? sens : null), Date(du), Date(au), Entier(page), Entier(taille)], ct);

    /// <summary>Script 123 (H2-3) : un échange de SON officine légère, avec les deux officines (page imprimable).</summary>
    public Task<TableEcran> TitulaireLegereEchangeAsync(string empreinteJeton, Guid officine, Guid echange, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_echange($1, $2, $3)", [Texte(empreinteJeton), Uuid(officine), Uuid(echange)], ct);

    /// <summary>Script 123 (H2-3) : balance par confrère sur une période (donné, reçu, contesté ; solde à la fin de la période ; paginée).</summary>
    public Task<TableEcran> TitulaireLegereBalanceAsync(string empreinteJeton, Guid officine, DateOnly? du, DateOnly? au, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_balance($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Uuid(officine), Date(du), Date(au), Entier(page), Entier(taille)], ct);

    /// <summary>Script 124 (H2-4) : confrères équipés reliés (relation acceptée) de SON officine légère, avec la wilaya (code et nom).</summary>
    public Task<TableEcran> TitulaireLegereConfreresAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_confreres($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Script 124 (H2-4) : règlement déclaré par la légère (sens vu d'elle : recu ou verse), à confirmer par le confrère ; code « echange ».</summary>
    public Task<string> TitulaireLegereReglementDeclarerAsync(string empreinteJeton, string? empreinteCode, Guid officine, Guid? confrere, string? sens,
        string? mode, decimal? montant, string? reference, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_reglement_declarer($1, $2, $3, $4, $5, $6, $7, $8)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), UuidNul(confrere), Texte(sens), Texte(mode), Numerique(montant), Texte(reference)], ct);

    /// <summary>Script 124 (H2-4) : réponse de la légère à un mouvement (reglement ou echange) : confirmer (code « echange »), contester (raison) ou
    /// annuler son propre règlement encore sans réponse.</summary>
    public Task<string> TitulaireLegereMouvementTraiterAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? nature, Guid mouvement,
        string? decision, string? raison, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_mouvement_traiter($1, $2, $3, $4, $5, $6, $7)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(nature), Uuid(mouvement), Texte(decision), Texte(raison)], ct);

    /// <summary>Script 124 (H2-4) : règlements de SON officine légère (filtres confrère, état, période ; paginés).</summary>
    public Task<TableEcran> TitulaireLegereReglementsAsync(string empreinteJeton, Guid officine, Guid? confrere, string? etat, DateOnly? du, DateOnly? au,
        int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_reglements($1, $2, $3, $4, $5, $6, $7, $8)",
            [Texte(empreinteJeton), Uuid(officine), UuidNul(confrere), Texte(etat), Date(du), Date(au), Entier(page), Entier(taille)], ct);

    /// <summary>Script 124 (H2-4) : règlements et échanges annoncés par les confrères, à confirmer ou contester par la légère.</summary>
    public async Task<(long Reglements, long Echanges)> TitulaireLegereAConfirmerAsync(string empreinteJeton, Guid officine, CancellationToken ct)
    {
        var t = await LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_a_confirmer($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);
        return t.Lignes.Count == 1 ? (t.Valeur(t.Lignes[0], "reglements") as long? ?? 0, t.Valeur(t.Lignes[0], "echanges") as long? ?? 0) : (0, 0);
    }

    /// <summary>Script 116 (éditeur) : état de la mise à niveau d'une officine légère vers la version équipée.</summary>
    public Task<TableEcran> MiseANiveauAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_mise_a_niveau($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Script 116 (éditeur) : préparer le passage (30 jours) et émettre un code d'activation de mise à niveau (24 h, empreinte seule).</summary>
    public async Task<string> MiseANiveauPreparerAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? motif, string empreinteActivation,
        CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut FROM cloud_ecran_legere_mise_a_niveau_preparer($1, $2, $3, $4, $5)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(Borne(motif, 400)), Texte(empreinteActivation) });
        return await cmd.ExecuteScalarAsync(ct) as string ?? "refuse";
    }

    /// <summary>Script 116 (éditeur) : annuler la préparation (codes non utilisés expirés).</summary>
    public Task<string> MiseANiveauAnnulerAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_mise_a_niveau_annuler($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(Borne(motif, 400))], ct);

    /// <summary>Script 115 : texte d'offre de l'éditeur et demande de démonstration ouverte de SON officine légère (une ligne, aucune sans accès).</summary>
    public Task<TableEcran> TitulaireLegerePassageAsync(string empreinteJeton, Guid officine, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_passage($1, $2)", [Texte(empreinteJeton), Uuid(officine)], ct);

    /// <summary>Script 115 : demande de démonstration du logiciel complet par le titulaire (code « passage » ; message jamais journalisé).</summary>
    public Task<string> TitulaireLegerePassageDemanderAsync(string empreinteJeton, string? empreinteCode, Guid officine, string? creneau, string? message,
        CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_passage_demander($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(officine), Texte(Borne(creneau, 20)), Texte(Borne(message, 400))], ct);

    /// <summary>Script 115 (éditeur) : demandes de démonstration, filtrées par état, paginées.</summary>
    public Task<TableEcran> PassageListeAsync(string empreinteJeton, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_passage_liste($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Script 115 (éditeur) : texte d'offre et nombre de demandes ouvertes.</summary>
    public Task<TableEcran> PassageReglageAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_passage_reglage($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Script 115 (éditeur) : demande de démonstration traitée (code « legere », motif).</summary>
    public Task<string> PassageTraiterAsync(string empreinteJeton, string? empreinteCode, Guid demande, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_passage_traiter($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(empreinteCode), Uuid(demande), Texte(Borne(motif, 400))], ct);

    /// <summary>Script 115 (éditeur) : texte d'offre de passage (vide = retiré ; code « legere », motif).</summary>
    public Task<string> PassageOffreAsync(string empreinteJeton, string? empreinteCode, string? texte, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_passage_offre($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(empreinteCode), Texte(Borne(texte, 400)), Texte(Borne(motif, 400))], ct);

    /// <summary>Lot 6 H2-5, script central 126 (titulaire léger) : recherche dans le référentiel, sans psychotrope, stupéfiant ni retiré.</summary>
    public Task<TableEcran> TitulaireLegereProduitsAsync(string empreinteJeton, Guid officine, string? texte, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_produits($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Uuid(officine), Texte(Borne(texte, 60)), Entier(page), Entier(taille)], ct);

    /// <summary>Script central 126 : produits choisis pour la demande en cours (mêmes exclusions), dans l'ordre donné.</summary>
    public Task<TableEcran> TitulaireLegereProduitsChoisisAsync(string empreinteJeton, Guid officine, IReadOnlyList<long> ids, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_produits_choisis($1, $2, $3)",
            [Texte(empreinteJeton), Uuid(officine), new NpgsqlParameter { Value = ids.Take(20).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint }], ct);

    /// <summary>Script central 126 : envoi d'une demande à un confrère relié (sans code) ; statut et n° DEM.</summary>
    public async Task<(string Statut, string? Numero)> TitulaireLegereDemandeEnvoyerAsync(string empreinteJeton, Guid officine, Guid? destinataire, bool? patientAttend,
        string lignesJson, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, numero FROM cloud_ecran_titulaire_legere_demande_envoyer($1, $2, $3, $4, $5)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Uuid(officine), UuidNul(destinataire),
            new() { Value = (object?)patientAttend ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean }, Json(lignesJson) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1));
    }

    /// <summary>Script central 126 : demandes envoyées par l'officine légère (filtre d'état), paginées.</summary>
    public Task<TableEcran> TitulaireLegereDemandesEnvoyeesAsync(string empreinteJeton, Guid officine, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_titulaire_legere_demandes_envoyees($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Uuid(officine), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Script central 126 : annulation d'une demande envoyée ou acceptée (raison).</summary>
    public Task<string> TitulaireLegereDemandeAnnulerAsync(string empreinteJeton, Guid officine, Guid demande, string? raison, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_demande_annuler($1, $2, $3, $4)",
            [Texte(empreinteJeton), Uuid(officine), Uuid(demande), Texte(Borne(raison, 300))], ct);

    /// <summary>Script central 126 : « reçu » d'une demande remise par le confrère.</summary>
    public Task<string> TitulaireLegereDemandeRecueAsync(string empreinteJeton, Guid officine, Guid demande, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_titulaire_legere_demande_recue($1, $2, $3)", [Texte(empreinteJeton), Uuid(officine), Uuid(demande)], ct);

    /// <summary>Lot 6 H2-0, script central 125 (éditeur) : état du référentiel des produits (dernière version chargée), aucune ligne si rien.</summary>
    public Task<TableEcran> ReferentielProduitsEtatAsync(string empreinteJeton, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_referentiel_produits_etat($1)", [Texte(empreinteJeton)], ct);

    /// <summary>Script central 125 (éditeur) : fichiers de nomenclature gardés (les plus récents d'abord), paginés.</summary>
    public Task<TableEcran> ReferentielFichiersAsync(string empreinteJeton, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_referentiel_fichiers($1, $2, $3)", [Texte(empreinteJeton), Entier(page), Entier(taille)], ct);

    /// <summary>Script central 125 (éditeur) : recherche dans le référentiel (texte, classe, situation), paginée.</summary>
    public Task<TableEcran> ReferentielProduitsAsync(string empreinteJeton, string? texte, string? classe, string? situation, int page, int taille,
        CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_referentiel_produits($1, $2, $3, $4, $5, $6)",
            [Texte(empreinteJeton), Texte(Borne(texte, 60)), Texte(classe), Texte(situation), Entier(page), Entier(taille)], ct);

    /// <summary>Script central 125 (éditeur) : contenu d'un fichier de nomenclature gardé ; null si inconnu.</summary>
    public async Task<byte[]?> ReferentielFichierContenuAsync(string empreinteJeton, long fichier, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT contenu FROM cloud_ecran_editeur_referentiel_fichier_contenu($1, $2)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Bigint(fichier) });
        return await cmd.ExecuteScalarAsync(ct) as byte[];
    }

    /// <summary>Lot 6 H2-7, script central 128 (éditeur) : invitations reçues des postes, filtre d'état, paginées (nouvelles d'abord).</summary>
    public Task<TableEcran> LegereInvitationsAsync(string empreinteJeton, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_editeur_legere_invitations($1, $2, $3, $4)",
            [Texte(empreinteJeton), Texte(etat), Entier(page), Entier(taille)], ct);

    /// <summary>Script central 128 (éditeur) : invitation prise en charge (traitee) ou écartée (raison) ; rend le statut.</summary>
    public Task<string> LegereInvitationTraiterAsync(string empreinteJeton, Guid invitation, string? etat, string? raison, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_editeur_legere_invitation_traiter($1, $2, $3, $4)",
            [Texte(empreinteJeton), Uuid(invitation), Texte(etat), Texte(Borne(raison, 200))], ct);

    /// <summary>Script central 125 (éditeur) : chargement des lignes lues dans le fichier (code « legere »).</summary>
    public Task<string> ReferentielProduitsChargerAsync(string empreinteJeton, string? empreinteCode, long fichier, string lignesJson, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_editeur_referentiel_produits_charger($1, $2, $3, $4)",
            [Texte(empreinteJeton), Texte(empreinteCode), Bigint(fichier), Json(lignesJson)], ct);

    /// <summary>Destinataires d'un courriel de changement (éditeur) : titulaire de l'officine, ou de toutes les officines légères non
    /// résiliées (officine null). L'adresse ne sert qu'à l'envoi : jamais affichée, jamais notée.</summary>
    public async Task<IReadOnlyList<(Guid Officine, string Nom, string Email)>> LegereDestinatairesAsync(string empreinteJeton, Guid? officine, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT officine, nom, email FROM cloud_ecran_legere_destinataires($1, $2)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), UuidNul(officine) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<(Guid, string, string)>();
        while (await r.ReadAsync(ct)) liste.Add((r.GetGuid(0), r.GetString(1), r.GetString(2)));
        return liste;
    }

    /// <summary>Sort du courriel de changement au journal des accès (sujet : fiche, etat, service, general ; résultat : ok, echec, sans_reglage).</summary>
    public async Task LegereNoterAvisAsync(string empreinteJeton, Guid? officine, string sujet, string resultat, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_legere_noter_avis($1, $2, $3, $4)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), UuidNul(officine), Texte(sujet), Texte(resultat) });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    // ------------------------------------------------------------------ version légère, sous-lot 1f (script central 113) : premières demandes
    /// <summary>Lien de première demande (n° tiré par l'écran, empreintes du jeton et du code seulement) : statut, échéance, identifiant de la clé.</summary>
    public async Task<(string Statut, DateTimeOffset? Expire, string? CleId)> DemandeLienCreerAsync(string empreinteJeton, string? empreinteCode, string? motif,
        string? email, Guid lien, string jetonSha256, string codeEmpreinte, string indice, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, expire_le, cle_id FROM cloud_ecran_legere_demande_lien_creer($1, $2, $3, $4, $5, $6, $7, $8)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Texte(empreinteCode), Texte(Borne(motif, 400)), Texte(Borne(email, 300)), Uuid(lien),
            Texte(jetonSha256), Texte(codeEmpreinte), Texte(Borne(indice, 100)) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetFieldValue<DateTimeOffset>(1), r.IsDBNull(2) ? null : r.GetString(2));
    }

    public Task<string> DemandeLienAnnulerAsync(string empreinteJeton, string? empreinteCode, Guid lien, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_demande_lien_annuler($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(empreinteCode), Uuid(lien), Texte(Borne(motif, 400))], ct);

    /// <summary>Sort d'un des deux courriels du lien (quoi : lien, code ; résultat : ok, echec, sans_reglage).</summary>
    public async Task DemandeLienNoterEnvoiAsync(string empreinteJeton, Guid lien, string quoi, string resultat, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_legere_demande_lien_noter_envoi($1, $2, $3, $4)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Uuid(lien), Texte(quoi), Texte(resultat) });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<TableEcran> DemandeLiensAsync(string empreinteJeton, string? etat, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_demande_liens($1, $2, $3, $4)", [Texte(empreinteJeton), Texte(etat), Entier(page), Entier(taille)], ct);

    public Task<TableEcran> DemandeListeAsync(string empreinteJeton, string? texte, string? etat, string? formule, string? wilaya, int page, int taille, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_demande_liste($1, $2, $3, $4, $5, $6, $7)",
            [Texte(empreinteJeton), Texte(texte), Texte(etat), Texte(formule), Texte(wilaya), Entier(page), Entier(taille)], ct);

    public Task<TableEcran> DemandeFicheAsync(string empreinteJeton, Guid demande, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_demande_fiche($1, $2)", [Texte(empreinteJeton), Uuid(demande)], ct);

    /// <summary>Script 114 : valeurs envoyées par le pharmacien pour les champs corrigés depuis par l'éditeur (vide si jamais corrigée).</summary>
    public Task<TableEcran> DemandeOrigineAsync(string empreinteJeton, Guid demande, CancellationToken ct) =>
        LireAsync(null, null, "SELECT * FROM cloud_ecran_legere_demande_origine($1, $2)", [Texte(empreinteJeton), Uuid(demande)], ct);

    /// <summary>Script 114 : correction d'une demande reçue par l'éditeur (code « demande », motif ; jamais l'e-mail).</summary>
    public Task<string> DemandeModifierAsync(string empreinteJeton, string? empreinteCode, Guid demande, string? motif, DemandeCorrigee c, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_demande_modifier($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(demande), Texte(Borne(motif, 400)), Texte(Borne(c.Formule, 20)), Texte(Borne(c.Nom, 140)),
             Texte(Borne(c.Adresse, 320)), Texte(Borne(c.Wilaya, 4)), EntierNul(c.Commune), Texte(Borne(c.Telephone, 40)), Texte(Borne(c.NomTitulaire, 140)),
             Texte(Borne(c.TelephoneTitulaire, 40)), Texte(Borne(c.Agrement, 60))], ct);

    /// <summary>Enveloppe chiffrée de la photo de l'agrément (code exigé, lecture journalisée) : statut, identifiant de clé, octets.</summary>
    public async Task<(string Statut, string? CleId, byte[]? Enveloppe)> DemandePieceLireAsync(string empreinteJeton, string? empreinteCode, Guid demande, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, cle_id, enveloppe FROM cloud_ecran_legere_demande_piece_lire($1, $2, $3)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Texte(empreinteCode), Uuid(demande) });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetFieldValue<byte[]>(2));
    }

    /// <summary>Sort de l'ouverture de la pièce (affichee, illisible, type_refuse, cle_absente) ; jamais le contenu.</summary>
    public async Task DemandePieceNoterAsync(string empreinteJeton, Guid demande, string resultat, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_legere_demande_piece_noter($1, $2, $3)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Uuid(demande), Texte(resultat) });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<string> DemandeDeciderAsync(string empreinteJeton, string? empreinteCode, Guid demande, string? decision, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_demande_decider($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(demande), Texte(Borne(decision, 30)), Texte(Borne(motif, 400))], ct);

    public async Task DemandeNoterAvisAsync(string empreinteJeton, Guid demande, string resultat, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT cloud_ecran_legere_demande_noter_avis($1, $2, $3)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] { Texte(empreinteJeton), Uuid(demande), Texte(resultat) });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public Task<string> DemandeEffacerAsync(string empreinteJeton, string? empreinteCode, Guid demande, string? quoi, string? motif, CancellationToken ct) =>
        StatutAsync("SELECT cloud_ecran_legere_demande_effacer($1, $2, $3, $4, $5)",
            [Texte(empreinteJeton), Texte(empreinteCode), Uuid(demande), Texte(Borne(quoi, 20)), Texte(Borne(motif, 400))], ct);

    /// <summary>Officine légère créée depuis une demande « legere » reçue (mêmes contrôles que LegereCreerAsync, une seule transaction).</summary>
    public async Task<(string Statut, Guid? Officine, Guid? Compte)> DemandeCreerAsync(string empreinteJeton, string? empreinteCode, Guid demande, NouvelleLegere n,
        string empreinteMotDePasse, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT statut, officine, compte FROM cloud_ecran_legere_demande_creer($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16)");
        cmd.Parameters.AddRange(new NpgsqlParameter[] {Texte(empreinteJeton), Texte(empreinteCode), Uuid(demande), Texte(Borne(n.Motif, 400)), Texte(Borne(n.Agrement, 60)),
            Booleen(n.RappelFait), Texte(Borne(n.Nom, 220)), Texte(Borne(n.Adresse, 320)), Texte(Borne(n.Telephone, 40)), Texte(Borne(n.Wilaya, 4)), EntierNul(n.Commune),
            Texte(Borne(n.Identifiant, 80)), Texte(Borne(n.NomTitulaire, 140)), Texte(Borne(n.TelephoneTitulaire, 40)), Texte(Borne(n.EmailTitulaire, 300)),
            Texte(empreinteMotDePasse)});
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetString(0), r.IsDBNull(1) ? null : r.GetGuid(1), r.IsDBNull(2) ? null : r.GetGuid(2));
    }

    private async Task<string> StatutAsync(string sql, NpgsqlParameter[] parametres, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddRange(parametres);
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    /// <summary>Texte borné avant l'envoi : coupé à une longueur toujours supérieure à celle que la base accepte, qui le refuse donc avec le statut
    /// du champ (jamais un champ facultatif vidé en silence).</summary>
    private static string? Borne(string? v, int max) => v is { } t && t.Length > max ? t[..max] : v;

    private async Task<TableEcran?> LireOuvertAsync(string jeton, Guid officine, (string Sql, NpgsqlParameter[] Parametres) requete, CancellationToken ct)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var ouvrir = new NpgsqlCommand("SELECT cloud_ecran_ouvrir($1, $2)", cnx, tx))
        {
            ouvrir.Parameters.Add(Texte(jeton));
            ouvrir.Parameters.AddWithValue(officine);
            if (await ouvrir.ExecuteScalarAsync(ct) is not true)
            {
                await tx.CommitAsync(ct);   // le refus est journalisé par la base
                return null;
            }
        }
        var table = await LireAsync(cnx, tx, requete.Sql, requete.Parametres, ct);
        await tx.CommitAsync(ct);
        return table;
    }

    private async Task<TableEcran> LireAsync(NpgsqlConnection? cnx, NpgsqlTransaction? tx, string sql, NpgsqlParameter[] parametres, CancellationToken ct)
    {
        await using var propre = cnx is null ? await db.OpenConnectionAsync(ct) : null;
        await using var cmd = new NpgsqlCommand(sql, cnx ?? propre, tx);
        cmd.Parameters.AddRange(parametres);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var colonnes = Enumerable.Range(0, r.FieldCount).Select(r.GetName).ToList();
        var lignes = new List<object?[]>();
        long total = -1;
        var iTotal = colonnes.IndexOf("total");
        var iId = colonnes.IndexOf("id");
        while (await r.ReadAsync(ct))
        {
            var valeurs = new object?[r.FieldCount];
            for (var i = 0; i < r.FieldCount; i++) valeurs[i] = r.IsDBNull(i) ? null : r.GetValue(i);
            if (iTotal >= 0 && valeurs[iTotal] is long t) total = t;
            // Liste des officines : une page vide rend une ligne sans officine qui porte le total
            if (iTotal >= 0 && iId >= 0 && valeurs[iId] is null) continue;
            lignes.Add(valeurs);
        }
        return new TableEcran(colonnes, lignes, total >= 0 ? total : lignes.Count);
    }

    private NpgsqlCommand Commande(string sql, params string?[] valeurs)
    {
        var cmd = db.CreateCommand(sql);
        foreach (var v in valeurs) cmd.Parameters.Add(Texte(v));
        return cmd;
    }

    private static NpgsqlParameter Texte(string? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };

    private static NpgsqlParameter Entier(int v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Integer };

    private static NpgsqlParameter Json(string v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Jsonb };

    private static NpgsqlParameter Uuid(Guid v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Uuid };

    private static NpgsqlParameter Bigint(long v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Bigint };

    private static NpgsqlParameter BigintNul(long? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint };

    private static NpgsqlParameter EntierNul(int? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer };

    private static NpgsqlParameter Numerique(decimal? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Numeric };

    private static NpgsqlParameter Booleen(bool v) => new() { Value = v, NpgsqlDbType = NpgsqlDbType.Boolean };

    private static NpgsqlParameter Date(DateOnly? v) => new() { Value = (object?)v ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date };
}

/// <summary>Saisie de la création d'une officine légère (script central 110) : vérification, fiche de l'officine, compte du titulaire.</summary>
public sealed record NouvelleLegere(string? Motif, string? Agrement, bool RappelFait, string? Nom, string? Adresse, string? Telephone, string? Wilaya, int? Commune,
    string? Identifiant, string? NomTitulaire, string? TelephoneTitulaire, string? EmailTitulaire);

/// <summary>Correction d'une première demande par l'éditeur (script central 114) : tous les champs de la demande sauf l'adresse e-mail.</summary>
public sealed record DemandeCorrigee(string? Formule, string? Nom, string? Adresse, string? Wilaya, int? Commune, string? Telephone, string? NomTitulaire,
    string? TelephoneTitulaire, string? Agrement);

/// <summary>Rapport d'une intervention (script central 106) : constat, travail fait, pièce changée, durée, essais, travail fini, composants installés
/// sur le nouvel ordinateur et retirés de l'ancien.</summary>
public sealed record RapportIntervention(string? Constat, string? Travail, string? Piece, int? DureeMinutes, string[] Essais, bool Fini, bool Installes, bool Retires);
