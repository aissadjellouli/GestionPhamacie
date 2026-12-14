using System.Text;
using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Copie de la GED vers le 2e serveur : contenu des commandes « copier-ged » (src/Pharma.Outils/CopierGed.cs : tire les fichiers, sans jamais rien
/// supprimer), « partager-ged » (PartagerGed.cs : partage en lecture seule et pare-feu 445 limité à une adresse) et « autoriser-lecture-copie-ged »
/// (AutoriserLectureCopieGed.cs). Les scripts livrés ne gardent que leur aide et leurs paramètres. Aucune commande n'est exécutée ici ; le comportement
/// (copie entre deux dossiers jetables avec le vrai robocopy, partage et pare-feu simulés) est essayé dans Pharma.Application.Tests
/// (OutilsSecondServeurTests).
/// </summary>
public class CopieGedSecondServeurTests
{
    private static string Copier() => Commande("CopierGed.cs");
    private static string Partager() => Commande("PartagerGed.cs");
    private static string ScriptCopier() => Script("copier-ged.ps1");

    private static string Script(string nom) => File.ReadAllText(Path.Combine(RacineDepot(), "scripts", "second-serveur", nom));
    private static string Commande(string nom) => File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Outils", nom));

    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    /// <summary>Texte de la commande sans les lignes de commentaire (« // » et « /// »).</summary>
    private static string Code(string source) => string.Join('\n', source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    [Fact]
    public void Copier_ne_supprime_jamais_rien_ni_miroir_ni_purge()
    {
        var code = Code(Copier());
        Assert.DoesNotContain("/MIR", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/PURGE", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/MOV", code, StringComparison.OrdinalIgnoreCase);   // /MOV et /MOVE suppriment la source
        Assert.DoesNotContain("Directory.Delete", code);
        Assert.DoesNotContain("File.Move", code);
        Assert.DoesNotContain("Directory.Move", code);
        // Seule suppression admise : le fichier de travail temporaire de robocopy
        foreach (Match m in Regex.Matches(code, @"File\.Delete\([^\n]*"))
            Assert.Contains("journalRobocopie", m.Value);
        // Ajout et mise à jour seulement, jamais un fichier plus ancien par-dessus un plus récent
        Assert.Contains("\"/E\", \"/XO\"", code);
        Assert.DoesNotContain("/IS", code);   // « même fichier » : forcerait la recopie
        Assert.DoesNotContain("/IT", code);
    }

    [Fact]
    public void Copier_lit_la_source_sans_jamais_y_ecrire()
    {
        var code = Code(Copier());
        // robocopy : la source est le premier argument, la destination le second
        Assert.Contains("p.Source, p.Destination, \"/E\"", code);
        // Aucune commande d'écriture ou de suppression visant la source
        foreach (var commande in new[] { "File.Delete", "File.WriteAllLines", "File.AppendAllLines", "Directory.CreateDirectory", "File.Copy", "icacls" })
            foreach (Match m in Regex.Matches(code, Regex.Escape(commande) + @"[^\n]*"))
                Assert.DoesNotMatch(@"\b(p\.)?[sS]ource\b(?!Ordonnances)", m.Value);
        // Refus si la source est injoignable, avant toute copie
        Assert.Contains("source injoignable", code);
        Assert.True(code.IndexOf("source injoignable", StringComparison.Ordinal) < code.IndexOf("\"robocopy.exe\"", StringComparison.Ordinal),
            "La source doit être contrôlée avant la copie.");
    }

    [Fact]
    public void Copier_essai_installer_desinstaller_et_tentatives_limitees()
    {
        var script = ScriptCopier();
        var code = Code(Copier());
        Assert.Contains("[switch]$Essai", script);
        Assert.Contains("[switch]$Installer", script);
        Assert.Contains("[switch]$Desinstaller", script);
        foreach (var p in new[] { "Essai", "Installer", "Desinstaller", "Maintenant", "ToutesLesMinutes" })
            Assert.Contains($"\"{p}\"", code);
        Assert.Contains("robocopie.Add(\"/L\")", code);   // simulation : liste sans copier
        Assert.Contains("$\"/R:{tentatives.", code);
        Assert.Contains("$\"/W:{attente.", code);
        Assert.Contains("[int]   $Tentatives             = 3", script);
        Assert.Contains("a.Entier(\"Tentatives\", 3)", code);
        Assert.DoesNotContain("/R:1000000", code);
        // Journal, code de sortie clair
        Assert.Contains("copie-ged-{c.Systeme.Maintenant().ToString(\"yyyyMM\"", code);
        Assert.Contains("new SortieDemandee(1)", code);
        Assert.Contains("return pire;", code);
        // Essai : ni journal, ni repère, ni tâche, ni compte, ni droit
        Assert.Equal(2, Regex.Matches(code, @"if \(essai\) return;").Count);   // Journal et EcrireEtat
        Assert.Contains("aucune tâche, aucun compte, aucun droit", code);
    }

    [Fact]
    public void Copier_tache_planifiee_sans_doublon_compte_dedie_non_administrateur()
    {
        var code = Code(Copier());
        var plateforme = Code(Commande("Plateforme.cs"));
        Assert.Contains("c.Planificateur.Creer(", code);
        Assert.Contains("c.Planificateur.Supprimer(nomTache)", code);
        // Compte limité (pas d'élévation), une seule copie à la fois, tâche remplacée si elle existe (pas de doublon)
        Assert.Contains("definition.Principal.RunLevel = 0;", plateforme);
        Assert.Contains("MultipleInstancesPolicy = 2;", plateforme);
        Assert.Contains("const int creerOuMettreAJour = 6", plateforme);
        // La tâche de copie n'est jamais élevée ; la seule tâche élevée est la fermeture du compte d'intervention (compte SYSTEM, CreerUneFoisSysteme)
        var debutCreer = plateforme.IndexOf("public void Creer(TachePlanifiee", StringComparison.Ordinal);
        var finCreer = plateforme.IndexOf("public void Supprimer(", debutCreer, StringComparison.Ordinal);
        Assert.True(debutCreer >= 0 && finCreer > debutCreer);
        Assert.DoesNotContain("RunLevel = 1", plateforme[debutCreer..finCreer]);
        Assert.Contains("a.Entier(\"ToutesLesMinutes\", 0)", code);
        Assert.Contains("[int]   $ToutesLesMinutes       = 0", ScriptCopier());
        // Depuis le 2026-11-17 : la tâche est déclenchée chaque minute, la fréquence est le réglage de l'application
        Assert.Contains("int Minutes = 1", plateforme);
        Assert.Contains("$\"PT{tache.Minutes}M\"", plateforme);
        Assert.DoesNotMatch(@"new TachePlanifiee\([^\n]*toutesLesMinutes", code);
        Assert.DoesNotMatch(@"SYSTEM", code);
        Assert.DoesNotContain("NetLocalGroup", plateforme);               // le compte n'est dans aucun groupe (surtout pas Administrateurs)
        Assert.DoesNotContain("LocalGroup", code);
        // Droit de modification limité à la GED locale et au dossier de journaux de la copie (jamais à la source)
        Assert.Contains("[d, \"/grant\", $\"{compte}:(OI)(CI)M\"]", code);
        Assert.Contains("paires.Select(p => p.Destination).Append(dossierJournaux)", code);
    }

    [Fact]
    public void Copier_la_tache_relance_l_outil_compile_jamais_un_script_lisible_et_sans_mot_de_passe()
    {
        var code = Code(Copier());
        // Le dossier scripts n'est lisible que par les administrateurs et le service : la tâche relance l'exécutable (Api\ : lecture et exécution pour tous)
        Assert.Contains("c.ExecutableOutil", code);
        Assert.Contains("\"Tracodex.Api.exe\"", code);
        Assert.Contains("outil copier-ged --Source", code);
        Assert.DoesNotContain("powershell.exe", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(".ps1 -", code);
        // Un guillemet dans une valeur est refusé : la ligne de la tâche est une chaîne, imposée par le Planificateur
        Assert.Contains("Un guillemet n'est pas admis", code);
    }

    [Fact]
    public void Copier_frequence_lue_dans_la_base_locale_en_lecture_seule_defaut_5_ne_bloque_jamais()
    {
        var script = ScriptCopier();
        var code = Code(Copier());
        // Lecture seule : une seule requête SELECT, session en lecture seule, sans invite de mot de passe, délai court
        Assert.Contains("SELECT ged_copie_minutes FROM surveillance_replication WHERE id = 1", code);
        Assert.Contains("default_transaction_read_only=on", code);
        Assert.Contains("statement_timeout=5000", code);
        Assert.Contains("[\"PGCONNECT_TIMEOUT\"] = \"5\"", code);
        Assert.Contains("\"-U\", compteLecture, \"-d\", baseNom, \"-w\", \"-X\"", code);
        foreach (var interdit in new[] { "INSERT ", "UPDATE ", "DELETE ", "ALTER ", "CREATE ", "DROP ", "TRUNCATE ", "GRANT " })
            Assert.DoesNotContain(interdit, code, StringComparison.Ordinal);
        // Compte dédié sans mot de passe : ni postgres, ni le compte de l'API, ni PGPASSWORD
        Assert.Contains("[string]$CompteLecture          = \"pharma_ged_lecture\"", script);
        Assert.Contains("a.Texte(\"CompteLecture\", \"pharma_ged_lecture\")", code);
        Assert.DoesNotMatch("CompteLecture\"?,?\\s*\"(postgres|pharma_app)\"", code);
        Assert.DoesNotContain("PGPASSWORD", code);
        Assert.DoesNotContain("pgpass", code, StringComparison.OrdinalIgnoreCase);
        // Défaut 5 minutes, bornes 1 à 60
        Assert.Contains("MinutesParDefaut = 5", code);
        Assert.Contains("valeur < 1 || valeur > 60", code);
        // Échec de lecture : défaut, journal, la copie continue (aucun refus ni sortie sur ce chemin)
        var debut = code.IndexOf("minutes = lu.Minutes;", StringComparison.Ordinal);
        var lecture = code[debut..code.IndexOf("var maintenantUtc = ", debut, StringComparison.Ordinal)];
        Assert.Contains("par défaut", lecture);
        Assert.Contains("Journal(", lecture);
        Assert.DoesNotContain("Refuser", lecture);
        Assert.DoesNotContain("return", lecture);
        // Repère de dernière copie réussie ; priorité expliquée dans l'aide ; la tâche n'embarque ni -Maintenant ni -ToutesLesMinutes
        Assert.Contains("derniere-copie-ged.txt", code);
        Assert.Contains("[switch]$Maintenant", script);
        Assert.Contains("-Maintenant (copie tout de suite, repère ignoré) > -ToutesLesMinutes (impose N, pour les essais) > réglage de", script);
        Assert.Contains("la tâche installée n'en porte aucun", script);
        Assert.DoesNotMatch("var arguments =[^\\n]*--(Maintenant|ToutesLesMinutes)", code);
        Assert.Contains("throw Refuser(\"-ToutesLesMinutes et -Maintenant ne servent qu'à copier en ligne de commande", code);
    }

    [Fact]
    public void Autoriser_lecture_role_dedie_sans_mot_de_passe_boucle_locale_seulement_une_seule_colonne()
    {
        var script = Script("autoriser-lecture-copie-ged.ps1");
        var code = Code(Commande("AutoriserLectureCopieGed.cs"));
        Assert.Contains("[string]$Role      = \"pharma_ged_lecture\"", script);
        Assert.Contains("[switch]$Essai", script);
        Assert.Contains("a.Texte(\"Role\", \"pharma_ged_lecture\")", code);
        // Rôle : connexion seulement, aucun droit, pas de mot de passe
        Assert.Contains("CREATE ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOINHERIT NOREPLICATION CONNECTION LIMIT 5", code);
        Assert.DoesNotContain("PASSWORD", code.Replace("MotDePasse", "").Replace("mdp", ""), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SET default_transaction_read_only = on", code);
        // Droit : cette seule colonne, jamais la table
        Assert.Contains("GRANT SELECT (ged_copie_minutes) ON public.surveillance_replication TO %I", code);
        Assert.DoesNotMatch("GRANT\\s+(ALL|INSERT|UPDATE|DELETE)", code);
        // pg_hba.conf : authentification Windows (SSPI, décision du titulaire du 2026-11-17) pour ce rôle seul, boucle locale seulement,
        // jamais « all », jamais un réseau ; aucune ligne « trust » ajoutée, les anciennes sont retirées
        Assert.Contains("host    {baseNom}    {role}    127.0.0.1/32    sspi    map={carte}", code);
        Assert.Contains("host    {baseNom}    {role}    ::1/128         sspi    map={carte}", code);
        Assert.DoesNotMatch(@"\$""host\s+\{baseNom\}\s+\{role\}\s+\S+\s+trust", code);
        Assert.Contains(@"^\s*host\s+{Regex.Escape(baseNom)}\s+{Regex.Escape(role)}\s+\S+\s+trust\b", code);
        Assert.Contains("contenu.Where(l => !ancienTrust.IsMatch(l))", code);
        // pg_ident.conf : seul le compte Windows de la tâche, sur ce PC, devient pharma_ged_lecture (jamais une expression régulière)
        Assert.Contains("[string]$CompteWindows = \"PharmaGedCopie\"", script);
        Assert.Contains("$\"{compteWindows}@{OutilsSecondServeur.NomOrdinateur(c)}\"", code);
        Assert.Contains("$\"{carte}    {identite}    {role}", code);
        Assert.DoesNotMatch(@"\{carte\}\s+/", code);
        Assert.Contains("pg_hba_file_rules WHERE error IS NOT NULL", code);
        Assert.Contains("pg_ident_file_mappings WHERE error IS NOT NULL", code);
        Assert.DoesNotContain("0.0.0.0", code);
        Assert.DoesNotMatch("host\\s+\\S+\\s+all\\b", code);
        Assert.Contains("CopierAvant(hba)", code);                           // copie gardée avant toute modification
        Assert.Contains("CopierAvant(ident)", code);
        Assert.Contains("File.Copy(fichier, copie)", code);
        Assert.Contains("pg_reload_conf()", code);
        Assert.DoesNotContain("RedemarrerAsync", code);
        Assert.DoesNotContain("File.Delete", code);
        // Superutilisateur : mot de passe saisi, jamais écrit
        Assert.Contains("DemanderSecret(", code);
        Assert.DoesNotMatch("(EcrireLigne|Avertissement|Etape|EcrireErreur|WriteAll|AppendAll)[^\\n]*mdpSuper", code);
        // La migration ne crée aucun rôle de connexion
        var migration = File.ReadAllText(Path.Combine(RacineDepot(), "database", "migration", "officine", "143_copie_ged_second_serveur_frequence.sql"));
        Assert.DoesNotMatch("(?im)^\\s*CREATE\\s+(ROLE|USER)", migration);
    }

    [Fact]
    public void Aucun_mot_de_passe_en_clair_dans_les_deux_commandes()
    {
        foreach (var source in new[] { Copier(), Partager() })
        {
            var code = Code(source);
            Assert.DoesNotMatch(@"\b(mdp|motDePasse|password)\w*\s*=\s*""[^""]+""", code);   // pas de mot de passe littéral
            Assert.DoesNotMatch(@"(EcrireLigne|EcrireErreur|Avertissement|Etape|Journal|WriteAll|AppendAll)\([^\n]*\bmdp\b", code);
            Assert.DoesNotContain("cmdkey", code);
            Assert.DoesNotContain("net use", code);                                     // le mot de passe passerait en ligne de commande
            Assert.DoesNotContain("\"net.exe\"", code);
            Assert.DoesNotMatch("\"(Mdp|MotDePasse|Password)\"", code);                 // pas de paramètre de mot de passe
        }
        // Le mot de passe est saisi à l'écran (jamais dans les paramètres de la tâche)
        Assert.Contains("DemanderSecret(", Copier());
        Assert.Contains("DemanderSecret(", Partager());
        Assert.DoesNotMatch(@"var arguments =[^\n]*mdp", Copier());
    }

    [Fact]
    public void Partager_lecture_seule_pour_le_seul_compte_de_copie_jamais_tout_le_monde()
    {
        var code = Code(Partager());
        Assert.Contains("c.Partages.CreerLectureSeule(p.Nom, p.Dossier, compte,", code);
        Assert.DoesNotMatch(@"(?i)Everyone|Tout le monde|S-1-1-0|WorldSid", code);
        // Le partage créé par Windows : une seule entrée (lecture), chiffrement exigé, énumération selon les droits, sans mise en cache hors ligne
        var plateforme = Code(Commande("Plateforme.cs"));
        var descripteur = plateforme[plateforme.IndexOf("public static byte[] DescripteurLecture", StringComparison.Ordinal)..];
        descripteur = descripteur[..descripteur.IndexOf("public IReadOnlyList<AccesPartage> Acces", StringComparison.Ordinal)];
        Assert.Single(Regex.Matches(descripteur, @"InsertAce\("));
        Assert.Contains("AceQualifier.AccessAllowed, unchecked((int)LectureMasque)", descripteur);
        Assert.DoesNotMatch(@"(?i)S-1-1-0|WorldSid|ToutMasque|ModificationMasque", descripteur);
        Assert.Contains("DrapeauxPartage = 0x0800 | 0x8000 | 0x0030", plateforme);   // AccessBased + chiffrement SMB + pas de cache
        Assert.Contains("LectureMasque = 0x1200A9", plateforme);
        // NTFS : lecture et exécution seulement, en ajout
        Assert.Contains("[p.Dossier, \"/grant\", $\"{compte}:(OI)(CI)RX\"]", code);
        Assert.DoesNotMatch(@"icacls[^\n]*/(inheritance|remove|deny|reset|setowner)", code);
        // Contrôle après création : tout autre compte est signalé
        Assert.Contains("c.Partages.Acces(p.Nom)", code);
        Assert.Contains("c.Avertissement(", code);
        // Compte sans groupe
        Assert.DoesNotContain("LocalGroup", code);
        Assert.DoesNotContain("NetLocalGroup", plateforme);
    }

    [Fact]
    public void Partager_pare_feu_445_adresse_unique_profil_prive_sans_doublon()
    {
        var script = Script("partager-ged.ps1");
        var code = Code(Partager());
        Assert.Matches(@"\[Parameter\(Mandatory\)\]\s*\[string\]\$AdresseSecond\s*,", script);
        Assert.Contains("[int]   $Port = 445", script);
        Assert.Contains("a.Entier(\"Port\", 445)", code);
        Assert.Contains("OutilsPareFeu.ControlerAdresseUnique(adresse", code);
        Assert.Contains("ni plage, ni masque, ni « Any »", code);
        Assert.Contains("c.PareFeu.AjouterEntrante(NomRegle, port, adresse,", code);
        Assert.DoesNotMatch(@"AjouterEntrante\(NomRegle, port, (null|""\*""|""Any"")", code);
        // Nom fixe, ancienne règle retirée avant la création
        Assert.Contains("public const string NomRegle = \"Tracodex SMB 445 GED (2e serveur)\"", code);
        Assert.True(code.IndexOf("if (anciennes.Count > 0) c.PareFeu.Supprimer(NomRegle);", StringComparison.Ordinal) < code.IndexOf("c.PareFeu.AjouterEntrante", StringComparison.Ordinal),
            "L'ancienne règle doit être retirée avant la création de la nouvelle.");
        // Avertissement si une autre règle ouvre 445
        Assert.Contains("OutilsPareFeu.ControlerAutresRegles(c, NomRegle, port)", code);
        Assert.Contains("OUVERTE À TOUT LE RÉSEAU", Commande("PareFeuCommun.cs"));
    }

    [Fact]
    public void Partager_essai_et_whatif_et_chaque_action_protegee()
    {
        var script = Script("partager-ged.ps1");
        Assert.Contains("[CmdletBinding(SupportsShouldProcess", script);
        Assert.Contains("[switch]$Essai", script);
        Assert.Contains("[switch]$Retirer", script);
        var code = Code(Partager());
        Assert.Contains("var simulation = a.Drapeau(\"Essai\") || a.Drapeau(\"WhatIf\");", code);
        Assert.Contains("[SIMULATION]", code);
        foreach (var commande in new[] { "c.Partages.CreerLectureSeule(", "c.Partages.Supprimer(p.Nom)", "c.PareFeu.AjouterEntrante(", "c.PareFeu.Supprimer(NomRegle)", "c.Comptes.Creer(", "\"icacls.exe\"" })
            foreach (var index in Occurrences(code, commande))
                Assert.Contains("OutilsPareFeu.Autorise(", code[Math.Max(0, index - 900)..index]);
        // La suppression du partage ne touche jamais aux documents
        Assert.DoesNotContain("File.Delete", code);
        Assert.DoesNotContain("Directory.Delete", code);
    }

    [Fact]
    public void Scripts_en_utf8_avec_signature_pour_windows_powershell_5_et_une_seule_ligne_d_appel()
    {
        foreach (var nom in new[] { "copier-ged.ps1", "partager-ged.ps1", "autoriser-lecture-copie-ged.ps1" })
        {
            var octets = File.ReadAllBytes(Path.Combine(RacineDepot(), "scripts", "second-serveur", nom));
            Assert.True(octets.Length > 3 && octets[0] == 0xEF && octets[1] == 0xBB && octets[2] == 0xBF, $"{nom} : UTF-8 avec signature (BOM) requis.");
            var texte = Encoding.UTF8.GetString(octets);
            Assert.Contains($"& (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil '{Path.GetFileNameWithoutExtension(nom)}' $PSBoundParameters $PSScriptRoot)", texte);
            Assert.DoesNotContain("commun.ps1", texte);
        }
        Assert.False(File.Exists(Path.Combine(RacineDepot(), "scripts", "second-serveur", "commun.ps1")), "commun.ps1 n'existe plus : ses fonctions sont dans l'outil.");
    }

    private static IEnumerable<int> Occurrences(string texte, string motif)
    {
        for (var i = texte.IndexOf(motif, StringComparison.Ordinal); i >= 0; i = texte.IndexOf(motif, i + 1, StringComparison.Ordinal))
            yield return i;
    }
}
