using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;
using Pharma.Shared;

namespace Pharma.Cloud.Web.Points;

/// <summary>Messages affichés (clé passée dans l'adresse après une action ; jamais un texte saisi renvoyé tel quel).</summary>
public static class Messages
{
    public static readonly Dictionary<string, string> Erreurs = new()
    {
        ["identifiants"] = "Identifiant ou mot de passe incorrect, ou compte bloqué un moment après plusieurs essais.",
        ["code_faux"] = "Code incorrect. Vérifiez-le et recommencez.",
        ["code_expire"] = "Code expiré ou déjà utilisé : demandez-en un nouveau.",
        ["code_epuise"] = "Trop d'essais : reconnectez-vous.",
        ["code_absent"] = "Aucun code en cours : demandez-en un.",
        ["trop_de_codes"] = "Trop de codes demandés : attendez un quart d'heure.",
        ["envoi"] = "Le code n'a pas pu être envoyé. Réessayez plus tard ou prévenez l'éditeur.",
        ["session"] = "Session terminée : reconnectez-vous.",
        ["mdp_actuel"] = "Mot de passe actuel incorrect.",
        ["mdp_identique"] = "Le nouveau mot de passe doit être différent de l'actuel.",
        ["mdp_confirmation"] = "Les deux saisies du nouveau mot de passe diffèrent.",
        ["regle"] = "Mot de passe refusé : 12 caractères au moins, des lettres et des chiffres, sans l'identifiant, pas trop répétitif.",
        ["motif"] = "Motif obligatoire : 5 à 300 caractères.",
        ["confirmation"] = "La confirmation ne correspond pas : ressaisissez exactement ce qui est demandé.",
        ["libelle"] = "Nom de l'officine obligatoire (200 caractères au plus).",
        ["serveur"] = "Serveur inconnu : principal ou second.",
        ["partie"] = "Officine partie : aucun nouveau code.",
        ["inconnu"] = "Élément introuvable ou déjà révoqué.",
        ["faux"] = "Code de confirmation incorrect : vérifiez-le, ou demandez-en un nouveau ici.",
        ["autre_action"] = "Ce code a été demandé pour une autre action : demandez-en un nouveau ici.",
        ["action_inconnue"] = "Action inconnue : le code n'a pas été envoyé.",
        ["expire"] = "Code de confirmation expiré : demandez-en un nouveau.",
        ["epuise"] = "Trop d'essais sur ce code : demandez-en un nouveau.",
        ["aucun"] = "Demandez d'abord un code de confirmation.",
        ["autorite"] = "Certificat public de l'autorité introuvable : code d'activation impossible (voir docs/ecrans-central.md).",
        ["officine"] = "Officine introuvable.",
        ["rattachement_inconnu"] = "Code de rattachement inconnu : vérifiez les 12 caractères, ou demandez un nouveau code.",
        ["rattachement_expire"] = "Code de rattachement expiré (30 minutes) : demandez-en un nouveau.",
        ["rattachement_utilise"] = "Code de rattachement déjà utilisé ou remplacé par un plus récent : demandez-en un nouveau.",
        ["rattachement_partie"] = "Cette officine est partie : rattachement impossible.",
        ["trop_d_essais"] = "Trop d'essais : attendez un quart d'heure avant de saisir un autre code.",
        ["officine_refusee"] = "Officine introuvable ou non rattachée à votre compte (ou droit absent).",
        // Lot S7.3 : ordres du titulaire
        ["ordre_refuse"] = "Ordre refusé : officine non rattachée, accès retiré ou droit « ordres » non accordé depuis le poste de l'officine.",
        ["ordre_hors_liste"] = "Ordre refusé : seuls l'essai de liaison, la sauvegarde et la vérification d'intégrité peuvent être demandés à distance.",
        ["ordre_partie"] = "Cette officine est partie : aucun ordre.",
        ["ordre_deja_en_cours"] = "Un ordre du même type attend déjà l'officine : attendez son résultat (ou son expiration, 24 heures).",
        ["ordre_trop_d_ordres"] = "Trop d'ordres envoyés : 10 par heure au plus.",
        // Lot S7.4 : réglages communs (rien n'est envoyé : tout ou rien)
        ["reglages_refuse"] = "Rien n'est envoyé : une officine choisie n'est pas rattachée à votre compte, son accès est retiré ou le droit « ordres » n'y est pas accordé depuis son poste.",
        ["reglages_partie"] = "Rien n'est envoyé : une officine choisie est partie.",
        ["reglages_deja_en_cours"] = "Rien n'est envoyé : une officine choisie a encore une proposition de réglages en attente (décision sur son poste, ou expiration après 24 heures).",
        ["reglages_trop_d_envois"] = "Trop d'envois de réglages : 5 par heure au plus.",
        ["reglages_hors_liste"] = "Rien n'est envoyé : réglage hors de la liste permise (seuils d'alerte de stock et de péremption seulement).",
        ["reglages_hors_bornes"] = "Rien n'est envoyé : une valeur n'est pas un nombre entier ou sort des bornes indiquées.",
        ["reglages_incoherent"] = "Rien n'est envoyé : l'alerte rouge doit être plus courte que l'alerte orange.",
        ["reglages_vide"] = "Rien n'est envoyé : saisissez au moins un réglage à proposer.",
        ["reglages_format"] = "Rien n'est envoyé : réglages illisibles.",
        ["reglages_aucune_officine"] = "Rien n'est envoyé : cochez au moins une officine.",
        ["reglages_trop_d_officines"] = "Rien n'est envoyé : 50 officines au plus par envoi.",
        // Lot S7.6 : envoi des codes réglé dans l'administration du site
        ["reglage_incomplet"] = "Envoi des codes non réglé : aucun code n'est parti. L'éditeur doit compléter « Envoi des codes » (serveur d'e-mail et mot de passe).",
        ["sms_indisponible"] = "Envoi des codes par SMS non disponible (aucun fournisseur retenu) : aucun code n'est parti. Prévenez l'éditeur.",
        ["sans_contact"] = "Votre compte n'a pas de contact pour le canal choisi (e-mail ou téléphone) : aucun code n'est parti. Prévenez l'éditeur.",
        // 2026-11-22 : les codes partent par e-mail (canal « E-mail », ou « E-mail et SMS » sans fournisseur SMS) et le compte n'a pas d'adresse
        ["sans_email"] = "Votre compte n'a pas d'adresse e-mail : aucun code n'est parti (les codes partent par e-mail, l'envoi par SMS n'est pas en service). Demandez à l'éditeur d'ajouter votre adresse e-mail (« Comptes »).",
        ["envoi_codes_canal"] = "Canal inconnu : e-mail, SMS ou les deux.",
        ["envoi_codes_serveur"] = "Serveur d'e-mail invalide : le nom seul, ex. smtp.gmail.com (sans « https:// », sans « :587 », sans espace).",
        ["envoi_codes_port"] = "Port invalide : un nombre de 1 à 65 535 (587 pour Gmail).",
        ["envoi_codes_tls"] = "Sécurité inconnue : STARTTLS ou TLS direct (jamais sans chiffrement).",
        ["envoi_codes_identifiant"] = "Identifiant invalide (254 caractères au plus, sans espace).",
        ["envoi_codes_expediteur"] = "Adresse d'expéditeur invalide.",
        ["envoi_codes_incomplet"] = "Rien n'est enregistré : l'e-mail exige le serveur, le port, l'identifiant, l'expéditeur et le mot de passe.",
        ["envoi_codes_cles"] = "Rien n'est enregistré : dossier des clés du central introuvable ou illisible (TRACODEX_CENTRAL_DOSSIER ou Ecrans:DossierCles, droits du dossier), le mot de passe ne peut pas être chiffré.",
        ["envoi_codes_sms"] = "Rien n'est enregistré : « SMS » seul est impossible tant qu'aucun fournisseur SMS n'est retenu (plus aucun code ne partirait). Choisissez « E-mail ».",
        ["essai_mot_de_passe"] = "Serveur, port, sécurité ou identifiant modifiés : ressaisissez le mot de passe d'application pour l'e-mail d'essai (le mot de passe enregistré ne part que vers le serveur enregistré).",
        ["essai_adresse"] ="Adresse de l'e-mail d'essai invalide.",
        ["essai_incomplet"] = "E-mail d'essai impossible : serveur, port, sécurité, identifiant, expéditeur et mot de passe nécessaires (saisis ou déjà enregistrés).",
        ["essai_identifiants"] = "Le serveur d'e-mail a refusé l'identifiant ou le mot de passe. Gmail : le mot de passe doit être un « mot de passe d'application » (16 lettres, validation en deux étapes activée), pas celui du compte ; l'identifiant est l'adresse Gmail complète.",
        ["essai_echec"] = "L'e-mail d'essai n'est pas parti : vérifiez le serveur, le port, la sécurité, l'identifiant et le mot de passe d'application. Aucun détail technique n'est affiché ici.",
        ["contact_inconnu"] = "Compte introuvable.",
        ["contact_email"] = "Adresse e-mail invalide.",
        ["contact_telephone"] = "Téléphone invalide : 8 à 15 chiffres, « + » permis en tête.",
        ["contact_sans_contact"] = "Refusé : un compte garde au moins un contact (e-mail ou téléphone).",
        ["contact_inchange"] = "Rien à changer : saisissez une nouvelle adresse, un nouveau numéro ou « - » pour retirer.",
        // Reste S7.2 (script central 038) : remise à zéro d'un mot de passe (éditeur), retrait d'un rattachement (titulaire)
        ["creation_identifiant"] = "Identifiant invalide : 3 à 60 caractères, minuscules, chiffres et « . _ - » (ex. titulaire.dupont).",
        ["creation_existe"] = "Cet identifiant est déjà pris : choisissez-en un autre.",
        ["creation_nom"] = "Nom obligatoire (120 caractères au plus).",
        ["creation_role"] = "Rôle : éditeur ou titulaire.",
        ["creation_contact"] = "Il faut au moins un contact (e-mail ou téléphone) : c'est là que partiront les codes du compte.",
        ["creation_email"] = "Adresse e-mail invalide.",
        ["creation_telephone"] = "Téléphone invalide : 8 à 15 chiffres, « + » permis en tête.",
        ["remise_inconnu"] = "Compte introuvable : rien n'est changé.",
        ["remise_soi_meme"] = "Votre propre mot de passe se change par « Mot de passe » (en-tête), jamais par une remise à zéro.",
        ["remise_inactif"] = "Compte désactivé : aucune remise à zéro.",
        ["remise_motif"] = "Motif obligatoire : 5 à 300 caractères (ex. « appel du titulaire, identité vérifiée »).",
        ["remise_confirmation"] = "Ressaisissez exactement l'identifiant du compte pour confirmer.",
        ["mdp_affiche"] = "Ce mot de passe provisoire a déjà été affiché (ou plus de 2 minutes ont passé) : il n'est plus visible. Refaites une remise à zéro si besoin.",
        ["retrait_refuse"] = "Officine introuvable, rattachée à un autre compte ou déjà retirée : rien n'est changé.",
        ["retrait_confirmation"] = "Ressaisissez exactement le nom de l'officine pour confirmer le retrait.",
        // Reste S7.3 (script central 038) : message à afficher sur les postes
        ["message_vide"] = "Message vide : saisissez le texte à afficher sur les postes.",
        ["message_trop_long"] = "Message trop long : 200 caractères au plus.",
        ["message_texte"] = "Message refusé : texte simple sur une ligne, sans balise (< >) ni caractère invisible.",
        ["message_lien"] = "Message refusé : aucun lien ni adresse de site (http, www., nom de domaine).",
        ["message_duree"] = "Durée d'affichage invalide : de 1 à 7 jours.",
        ["message_format"] = "Message illisible : rien n'est envoyé.",
        ["message_refuse"] = "Message refusé : officine non rattachée, accès retiré ou droit « ordres » non accordé depuis le poste de l'officine.",
        ["message_partie"] = "Cette officine est partie : aucun message.",
        ["message_deja_en_cours"] = "Un message attend déjà d'être relevé par l'officine : attendez son résultat (ou son expiration, 24 heures).",
        ["message_trop_d_ordres"] = "Trop d'ordres envoyés : 10 par heure au plus (messages compris).",
        // Script central 047 (réseau RS3a) : charte et réseaux par défaut
        ["reseau_refuse"] = "Refusé : officine non rattachée, accès retiré ou droit « Réseaux d'officines » non accordé depuis le poste de l'officine (Administration › Synchronisation › Accès à distance).",
        ["reseau_partie"] = "Cette officine est partie : aucun réseau.",
        ["reseau_version"] = "La charte a changé depuis l'ouverture de la page : relisez la version affichée, puis signez-la.",
        ["reseau_non_cochee"] = "Cochez « J'ai lu la charte et je m'engage à la respecter » pour signer.",
        ["reseau_deja_signee"] = "Cette version de la charte est déjà signée pour cette officine.",
        // Script central 057 : lecture de la charte avant la signature (le temps restant est affiché par la page elle-même)
        ["reseau_charte_non_lue"] = "Lisez la charte jusqu'à la dernière partie avant de signer.",
        ["reseau_charte_lecture_trop_rapide"] = "Prenez le temps de lire la charte : la signature n'est possible qu'après le temps minimal de lecture.",
        ["reseau_niveau"] = "Réseau inconnu : choisissez un réseau de la liste.",
        ["reseau_charte"] = "Signez d'abord la charte des réseaux pour cette officine.",
        ["reseau_localisation"] = "Localisation insuffisante pour ce réseau : renseignez la wilaya (et la commune pour la daïra et la commune) sur le poste, Administration › Réseau d'officines.",
        ["reseau_deja"] = "L'officine est déjà membre de ce réseau.",
        ["reseau_non_adherent"] = "L'officine n'est pas membre de ce réseau : rien n'est changé.",
        // Script central 049 (réseau RS3b) : réseaux d'entraide
        ["entraide_refuse"] = "Refusé : officine non rattachée, accès retiré ou droit « Réseaux d'officines » non accordé depuis le poste de l'officine (Administration › Synchronisation › Accès à distance).",
        ["entraide_partie"] = "Cette officine est partie : aucun réseau d'entraide.",
        ["entraide_charte"] = "Signez d'abord la charte des réseaux pour cette officine (page Charte).",
        ["entraide_intitule"] = "Intitulé invalide : de 3 à 60 caractères, lettres ou chiffres, sans balise (< >).",
        ["entraide_visibilite"] = "Choisissez la visibilité du réseau : public ou privé.",
        ["entraide_nom_refuse"] = "Intitulé refusé : il contient un nom réservé (marque, laboratoire, grossiste) ou un mot interdit.",
        // Script central 058 (F6) : un seul message pour « nom d'une officine non membre » et « nom de réseau déjà pris » (aucun oracle sur les noms)
        ["entraide_intitule_indisponible"] = "Cet intitulé n'est pas disponible.",
        ["entraide_trop"] = "Limite atteinte : 20 réseaux d'entraide par officine, ou 10 codes d'invitation valables par réseau.",
        ["entraide_reseau"] = "Réseau introuvable, dissous, privé ou dont l'officine n'est pas membre : rien n'est changé.",
        ["entraide_deja_membre"] = "L'officine est déjà membre de ce réseau d'entraide.",
        ["entraide_deja_demande"] = "Une demande d'entrée de cette officine attend déjà la réponse des membres de ce réseau.",
        ["entraide_invitation"] = "Code d'invitation inconnu, déjà utilisé ou expiré (7 jours) : demandez-en un nouveau à un membre.",
        ["entraide_demande"] = "Demande introuvable, déjà close, ou d'un réseau dont l'officine n'est pas membre.",
        ["entraide_deja_repondu"] = "Cette officine a déjà répondu à cette demande.",
        // Script central 053 (RS3c) : exclusion de 6 mois, votes, plaintes, dossiers de l'éditeur
        ["entraide_exclu"] = "Officine exclue de ce réseau d'entraide il y a moins de 6 mois : nouvelle demande impossible pour l'instant.",
        ["reseau_exclu"] = "Officine exclue de ce réseau par défaut il y a moins de 6 mois (décision de l'éditeur) : nouvelle adhésion impossible pour l'instant.",
        ["vote_refuse"] = "Refusé : officine non rattachée, accès retiré ou droit « Réseaux d'officines » non accordé depuis le poste de l'officine (Administration › Synchronisation › Accès à distance).",
        ["vote_reseau"] = "Réseau introuvable, dissous, ou dont l'officine n'est pas membre : rien n'est changé.",
        ["vote_petit"] = "Pas de vote dans un réseau de deux membres : chacun peut le quitter (ce qui le dissout).",
        ["vote_objet"] = "Choisissez l'objet du vote : expulsion, intitulé ou visibilité.",
        ["vote_vise"] = "Membre visé invalide : choisissez un autre membre de ce réseau (jamais votre propre officine).",
        ["vote_raison"] = "Motif de l'expulsion invalide : choisissez un motif ; « autre » demande un texte (300 caractères au plus, texte simple).",
        ["vote_rappel"] = "L'expulsion n'est possible qu'après un rappel à l'ordre : ce membre n'en a pas reçu dans ce réseau. Si la faute est grave, utilisez la demande pour faute grave.",
        ["vote_deja_ce_mois"] = "Une seule demande d'expulsion par membre et par mois contre la même pharmacie.",
        ["vote_deja_ouvert"] = "Un vote sur le même objet est déjà ouvert dans ce réseau : attendez son résultat (72 heures).",
        ["vote_intitule"] = "Intitulé invalide : de 3 à 60 caractères, lettres ou chiffres, sans balise (< >).",
        ["vote_nom_refuse"] = "Intitulé refusé : il contient un nom réservé (marque, laboratoire, grossiste) ou un mot interdit.",
        ["vote_intitule_indisponible"] = "Cet intitulé n'est pas disponible.",
        ["vote_visibilite"] = "Visibilité invalide : public ou privé.",
        ["vote_meme"] = "Valeur inchangée : le réseau a déjà cet intitulé ou cette visibilité.",
        ["vote_vote"] = "Vote introuvable, déjà clos, ou d'un réseau dont l'officine n'est pas membre.",
        ["vote_choix"] = "Choisissez pour, contre ou abstention.",
        ["vote_deja_vote"] = "Cette officine a déjà voté : un seul bulletin, secret.",
        ["vote_pas_vise"] = "Seul le membre visé par une expulsion peut y répondre.",
        ["vote_deja_repondu"] = "Réponse déjà donnée à ce vote.",
        ["vote_texte"] = "Réponse invalide : de 1 à 1 000 caractères, texte simple sans balise.",
        ["plainte_refuse"] = "Refusé : officine non rattachée, accès retiré ou droit « Réseaux d'officines » non accordé depuis le poste de l'officine (Administration › Synchronisation › Accès à distance).",
        ["plainte_reseau"] = "Réseau introuvable, dissous, ou dont l'officine n'est pas membre.",
        ["plainte_vise"] = "Pharmacie visée invalide : choisissez un autre membre de ce réseau.",
        ["plainte_suspendu"] = "Plaintes suspendues 30 jours : 3 plaintes infirmées en 90 jours.",
        ["plainte_faits"] = "Faits invalides : cochez seulement les faits proposés.",
        ["plainte_texte"] = "Texte invalide : 500 caractères au plus, texte simple sans balise.",
        ["plainte_deja"] = "Une plainte par jour contre la même pharmacie dans ce réseau.",
        // Script central 060 : demande d'expulsion pour faute grave (membre)
        ["faute_refuse"] = "Refusé : officine non rattachée, accès retiré ou droit « Réseaux d'officines » non accordé depuis le poste de l'officine (Administration › Synchronisation › Accès à distance).",
        ["faute_reseau"] = "Vous n'êtes pas membre de ce réseau.",
        ["faute_petit"] = "Moins de 3 membres : pas de vote possible.",
        ["faute_vise"] = "Membre visé invalide.",
        ["faute_motif"] = "Choisissez un motif dans la liste (divulgation des données, usurpation d'identité, fraude ou falsification).",
        ["faute_texte"] = "Décrivez les faits (10 à 500 caractères, sans balise).",
        ["faute_deja_ouverte"] = "Une demande est déjà en cours contre ce membre.",
        // Script central 060 : décision de l'éditeur sur une demande pour faute grave
        ["fautediteur_faute"] = "Demande inconnue ou déjà décidée.",
        ["fautediteur_decision"] = "Décision invalide.",
        ["fautediteur_texte"] = "Motif de la décision : 5 à 300 caractères.",
        ["fautediteur_reseau"] = "Réseau dissous, membre parti ou moins de 3 membres : seule « non prouvée » est possible.",
        ["dossierreseau_dossier"] = "Dossier introuvable ou déjà décidé.",
        ["dossierreseau_decision"] = "Choisissez la décision : exclusion de 6 mois ou classement.",
        ["dossierreseau_texte"] = "Motif invalide : de 5 à 300 caractères, texte simple (il est notifié à l'officine).",
        // Script central 051 (RS3d) : référentiels proposés par le central
        ["referentiel_refuse"] = "Refusé : officine non rattachée, accès retiré ou droit « ordres » non accordé depuis le poste de l'officine.",
        ["referentiel_partie"] = "Cette officine est partie : aucune proposition.",
        ["referentiel_sans_empreinte"] = "L'officine n'a encore envoyé aucune empreinte de ses référentiels (envoi une fois par jour, synchronisation activée) : rien à comparer.",
        ["referentiel_aucun_ecart"] = "Aucun écart à corriger : les référentiels de l'officine sont à jour (les lignes en trop encore utilisées ne sont jamais retirées).",
        ["referentiel_deja_en_cours"] = "Une proposition attend déjà la décision du titulaire sur le poste de l'officine (24 heures au plus).",
        ["referentiel_refus_memorise"] = "Proposition déjà refusée sur le poste pour cette version de la référence : rien n'est reproposé avant une nouvelle version.",
        ["referentiel_trop_d_ordres"] = "Trop de propositions : 3 par heure au plus.",
        // Script central 052 (éditeur) : noms refusés des réseaux d'entraide, référence des référentiels
        // Script central 062 (éditeur) : interrupteur « RS4 activé »
        ["rs4_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["rs4_format"] = "Choisissez d'activer ou de désactiver la recherche dans les réseaux.",
        ["rs4_conditions"] = "Activation refusée : cochez « Les conditions R1 à R5 sont levées » (avis du CNOP, cadre légal de la cession, droit de la concurrence, hébergeur agréé, modèle commercial).",
        ["rs4_limite_jour"] = "Recherches par jour : un nombre entier de 1 à 1000.",
        ["rs4_limite_minute"] = "Recherches par minute : un nombre entier de 1 à 100.",
        ["rs4_essais"] = "Quantités différentes par produit : un nombre entier de 1 à 10.",
        ["rs4_plafond"] = "Plafond de boîtes par recherche : un nombre entier de 1 à 20.",
        ["rs4_resultats"] = "Nombre de résultats par réponse : un nombre entier de 5 à 50.",
        ["rs4_inchange"] = "Rien n'est changé : la recherche dans les réseaux est déjà dans cet état.",
        ["nomrefuse_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["nomrefuse_libelle"] = "Nom invalide : de 2 à 60 caractères (au moins 2 lettres ou chiffres), sans balise (< >).",
        ["nomrefuse_categorie"] = "Choisissez la catégorie dans la liste.",
        ["nomrefuse_existe"] = "Ce nom figure déjà dans la liste (majuscules, accents et ponctuation ne comptent pas).",
        ["nomrefuse_inconnu"] = "Ce nom n'est plus dans la liste : rien n'est changé.",
        ["reference_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["reference_source"] = "Source obligatoire : de 5 à 300 caractères (texte, décret, JO), sans balise (< >).",
        // Scripts centraux 063 et 064 : pharmacies de garde
        ["garde_refuse"] = "Refusé : cette action n'est pas permise pour votre compte.",
        ["garde_pharmacie"] = "Pharmacie inconnue : choisissez-la dans la liste proposée (« Nom · Commune »).",
        ["garde_ambigue"] = "Plusieurs pharmacies portent ce nom et cette commune : prévenez l'éditeur.",
        ["garde_zone"] = "Choisissez la zone de la garde (commune ou wilaya de la pharmacie).",
        ["garde_type"] = "Choisissez le type de garde (nuit, vendredi, jour férié).",
        ["garde_periode"] = "Période invalide : début et fin à renseigner, la fin après le début, 7 jours au plus.",
        ["garde_passee"] = "Cette garde est déjà terminée : rien n'est inscrit.",
        ["garde_localisation"] = "Cette pharmacie n'a pas renseigné sa commune (Administration › Réseau d'officines, sur son poste) : elle ne peut pas être inscrite.",
        ["garde_hors_zone"] = "Cette garde est hors de vos zones de responsable.",
        ["garde_existe"] = "Cette pharmacie est déjà inscrite pour cette garde (même type, même début).",
        ["garde_inconnue"] = "Garde introuvable ou déjà retirée : rien n'est changé.",
        ["garde_terminee"] = "Cette garde est terminée : elle ne se retire plus.",
        ["gardesresp_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["gardesresp_compte"] = "Compte inconnu, désactivé ou qui n'est pas un compte titulaire : saisissez l'identifiant exact.",
        ["gardesresp_zone"] = "Zone inconnue : choisissez-la dans la liste proposée (Wilaya, Daïra ou Commune, avec le code de la wilaya).",
        ["gardesresp_existe"] = "Ce compte est déjà responsable de cette zone.",
        ["gardesresp_inconnu"] = "Cette désignation n'existe plus : rien n'est changé.",
        ["gardeconf_refuse"] = "Refusé : vous n'avez pas le droit « Réseaux d'officines » sur cette officine.",
        ["gardeconf_inconnue"] = "Cette garde n'est pas (ou plus) une garde de cette officine.",
        ["gardeconf_terminee"] = "Cette garde est terminée : elle ne se confirme plus.",
        ["gardeconf_deja"] = "Cette garde est déjà confirmée.",
        ["gardeimport_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["gardeimport_organisme"] = "Organisme invalide : de 2 à 200 caractères (DSP, conseil de l'Ordre…), sans balise (< >).",
        ["gardeimport_format"] = "Fichier illisible : une liste de gardes est attendue.",
        ["gardeimport_vide"] = "Fichier vide : une ligne d'en-tête, puis une ligne par garde.",
        ["gardeimport_aucune_valide"] = "Aucune ligne valide à publier : rejetez la liste (chaque ligne refusée garde son motif).",
        ["gardeimport_trop"] = "Trop de lignes : 2 000 au plus par fichier.",
        ["gardeimport_trop_de_lignes"] = "Trop de lignes : 2 000 au plus par fichier.",
        ["gardeimport_taille"] = "Fichier trop gros : 512 Ko au plus.",
        ["gardeimport_encodage"] = "Fichier illisible : enregistrez-le en UTF-8.",
        ["gardeimport_entete"] = "En-tête invalide : pharmacie ; commune ; zone ; type ; debut ; fin (séparateur « ; » ou « , »).",
        ["gardeimport_inconnu"] = "Liste introuvable.",
        ["gardeimport_decide"] = "Cette liste a déjà été publiée ou rejetée.",
        ["gardeimport_motif"] = "Motif obligatoire : de 3 à 300 caractères, sans balise (< >).",
        // Script central 040 : durée de vie du mot de passe provisoire, import de comptes
        ["session_inactivite"] = "Session fermée après inactivité : reconnectez-vous.",
        ["inactivite_editeur"] = "Durée d'inactivité de l'éditeur invalide : un nombre entier de minutes, de 5 à 60.",
        ["inactivite_titulaire"] = "Durée d'inactivité du titulaire invalide : un nombre entier de minutes, de 5 à 60.",
        ["provisoire_expire"] = "Mot de passe provisoire expiré : demandez à l'éditeur une remise à zéro.",
        ["duree_duree"] = "Durée invalide : un nombre entier de jours, de 1 à 30.",
        ["import_vide"] = "Fichier vide ou absent : choisissez un fichier CSV (ligne d'en-tête, puis une ligne par compte).",
        ["import_taille"] = "Fichier trop gros : 128 Ko au plus (200 comptes).",
        ["import_encodage"] = "Fichier illisible : enregistrez-le en UTF-8 (« CSV UTF-8 » dans le tableur).",
        ["import_entete"] = "En-tête invalide : la première ligne doit nommer les colonnes role ; identifiant ; nom ; email ; telephone (séparateur « ; » ou « , »).",
        ["import_trop_de_lignes"] = "Trop de lignes : 200 comptes au plus par fichier. Rien n'est créé.",
        ["import_lignes"] = "Rien n'est créé : corrigez les lignes signalées dans le fichier, puis déposez-le de nouveau.",
        ["import_apercu"] = "Aperçu expiré ou introuvable (15 minutes) : déposez le fichier de nouveau. Rien n'est créé.",
        ["import_existe"] = "Rien n'est créé : un identifiant a été pris entre-temps. Déposez le fichier de nouveau pour voir lequel.",
        ["import_erreur"] = "L'import n'a pas abouti : rien n'est créé.",
        // Scripts centraux 080 et 083 (éditeur) : Tracodex Qarib, vitrine publique
        ["vitrine_refuse"] = "Refusé : action réservée à l'éditeur, ou valeur refusée par le serveur central.",
        ["vitrine_format"] = "Choisissez d'ouvrir ou de couper Tracodex Qarib, ou renseignez les deux seuils.",
        ["vitrine_conditions"] = "Ouverture refusée : cochez les trois conditions (R1 avis du CNOP, R4 hébergeur, R7 avis juridique) une fois qu'elles sont levées.",
        ["vitrine_inchange"] = "Rien n'est changé : la valeur demandée est déjà celle en vigueur. Aucun code n'a été consommé.",
        ["vitrine_gardes"] = "Validité des gardes : un nombre entier d'heures de 1 à 48.",
        ["vitrine_silence"] = "Silence d'une officine : un nombre entier de jours de 3 à 90.",
        ["vitrinediff_refuse"] = "Refusé : action réservée à l'éditeur, ou valeur refusée par le serveur central.",
        ["vitrinediff_format"] = "Choisissez si le code QR figure sur les tickets de caisse.",
        ["vitrinediff_adresse"] = "Adresse publique invalide : https://, un nom de domaine, 8 à 200 caractères, sans espace, sans « ? » ni « # » (exemple : https://qarib.dz).",
        ["vitrinediff_adresse_requise"] = "Le code QR des tickets exige l'adresse publique officielle : renseignez-la d'abord.",
        ["vitrinediff_texte_fr"] = "Texte français : de 3 à 80 caractères sur une ligne, sans balise (< >).",
        ["vitrinediff_texte_ar"] = "Texte arabe : de 3 à 80 caractères sur une ligne, sans balise (< >).",
        ["vitrinement_refuse"] = "Refusé : action réservée à l'éditeur, ou valeur refusée par le serveur central.",
        ["vitrinement_format"] = "Formulaire des mentions légales illisible : rechargez la page et recommencez.",
        ["vitrinement_editeur"] = "Éditeur : chaque champ tient sur une ligne, sans balise (< >) ; 120 caractères au plus (adresse 300, forme juridique, RC, NIF et téléphone 60).",
        ["vitrinement_hebergeur"] = "Hébergeur : chaque champ tient sur une ligne, sans balise (< >) ; nom 120 caractères au plus, adresse 300, téléphone 60.",
        ["vitrinement_droits"] = "Contact pour exercer ses droits : l'adresse postale tient sur une ligne, sans balise (< >), 300 caractères au plus.",
        ["vitrinement_courriel"] = "Courriel invalide : une ligne, 120 caractères au plus, avec « @ » entouré de texte.",
        ["vitrinement_journal"] = "Durée du journal du proxy : un nombre entier de jours de 1 à 3650, ou vide.",
        ["vitrinement_inchange"] = "Rien n'est changé : les valeurs demandées sont déjà celles en vigueur. Aucun code n'a été consommé.",
        ["vitrinediff_inchange"] = "Rien n'est changé : les valeurs demandées sont déjà celles en vigueur. Aucun code n'a été consommé.",
        ["vitrineexcl_refuse"] = "Refusé : exclusion réservée à l'éditeur.",
        ["vitrineexcl_officine"] = "Officine inconnue ou partie : elle ne peut pas être exclue.",
        ["vitrineexcl_motif"] = "Motif invalide : de 3 à 300 caractères sur une ligne, sans balise (< >).",
        ["vitrineexcl_existe"] = "Cette officine est déjà exclue : rien n'est changé.",
        ["vitrinelever_refuse"] = "Refusé : levée réservée à l'éditeur.",
        ["vitrinelever_aucune"] = "Cette officine n'est pas exclue (ou l'exclusion est déjà levée) : rien n'est changé.",
        // Scripts centraux 091 et 092 (éditeur, lot C7) : Tracodex Qarib « ordonnance et réservation »
        ["patient_refuse"] = "Refusé : action réservée à l'éditeur, ou valeur refusée par le serveur central.",
        ["patient_format"] = "Demande d'ouverture illisible : rechargez la page et recommencez.",
        ["patient_charte"] = "Ouverture refusée : publiez d'abord la version 1 de la charte Qarib (écran « Charte Qarib »).",
        ["patient_conditions"] = "Ouverture refusée : cochez les cinq conditions (R1, R4, R7, juriste loi 18-07, ANPDP) une fois levées.",
        ["patient_inchange"] = "Rien n'est changé : la valeur demandée est déjà celle en vigueur. Aucun code n'a été consommé.",
        ["patientcoupure_refuse"] = "Refusé : coupure réservée à l'éditeur, ou valeur refusée par le serveur central.",
        ["patientcoupure_format"] = "Choisissez le motif de la coupure : maintenance ou problème de conformité.",
        ["patientcoupure_inchange"] = "Rien n'est changé : l'étape est déjà coupée pour ce motif. Aucun code n'a été consommé.",
        ["patientdelais_refuse"] = "Refusé : action réservée à l'éditeur, ou valeur refusée par le serveur central.",
        ["patientdelais_format"] = "Une valeur est illisible : un nombre entier (chiffres seuls), ou une heure au format HH:MM pour les horaires.",
        ["patientdelais_bornes"] = "Une valeur est hors bornes (indiquées dans chaque champ), ou la fermeture précède l'ouverture. Rien n'est enregistré.",
        ["patientdelais_inchange"] = "Rien n'est changé : les valeurs demandées sont déjà celles en vigueur. Aucun code n'a été consommé.",
        ["patientcharte_refuse"] = "Refusé : publication réservée à l'éditeur, ou texte refusé par le serveur central.",
        ["patientcharte_format"] = "Renseignez les trois textes (français, arabe, anglais).",
        ["patientcharte_texte"] = "Texte invalide : de 20 à 20 000 caractères dans chacune des trois langues, sans caractère de commande.",
        ["patientcharte_identique"] = "Aucun changement : les trois textes sont identiques à la dernière version publiée.",
        // Service matériel, lot 1 (script central 102) : fournisseurs, notes de suivi, catalogue, formules
        ["matfourn_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matfourn_raison"] = "Raison sociale invalide : de 2 à 120 caractères, sans balise (< >).",
        ["matfourn_contact"] = "Contact invalide : nom de 2 à 120 caractères, fonction de 2 à 80 caractères, sans balise (< >).",
        ["matfourn_telephone"] = "Téléphone invalide : 8 à 15 chiffres, « + » possible en tête.",
        ["matfourn_email"] = "E-mail du contact invalide.",
        ["matfourn_delai"] = "Délai de livraison invalide : de 0 à 365 jours, ou vide.",
        ["matfourn_mode"] = "Choisissez le mode de vente dans la liste.",
        ["matfourn_statut"] = "Choisissez le statut dans la liste.",
        ["matfourn_wilaya"] = "Wilaya inconnue : choisissez les wilayas couvertes dans la liste.",
        ["matfourn_existe"] = "Un fournisseur porte déjà cette raison sociale (majuscules et minuscules ne comptent pas).",
        ["matfourn_inconnu"] = "Fournisseur introuvable : rien n'est changé.",
        ["matnote_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matnote_texte"] = "Note invalide : de 3 à 500 caractères sur une ligne, sans balise (< >).",
        ["matnote_inconnu"] = "Fournisseur introuvable : la note n'est pas ajoutée.",
        ["matarticle_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matarticle_type"] = "Choisissez le type de matériel dans la liste.",
        ["matarticle_marque"] = "Marque invalide : de 1 à 60 caractères, sans balise (< >).",
        ["matarticle_modele"] = "Modèle invalide : de 1 à 80 caractères, sans balise (< >).",
        ["matarticle_reference"] = "Choisissez un modèle de la liste du type de matériel, ou « Autre » avec la marque et le modèle.",
        ["matarticle_fournisseur"] = "Choisissez un fournisseur de la liste ; un fournisseur arrêté ne reçoit pas de nouvel article.",
        ["matarticle_prix"] = "Prix d'achat invalide : nombre positif ou nul, deux décimales au plus.",
        ["matarticle_marge"] = "Marge invalide : nombre positif ou nul, deux décimales au plus ; 1 000 % au plus en pourcentage.",
        ["matarticle_garantie"] = "Garantie invalide : de 0 à 120 mois.",
        ["matarticle_essai"] = "Date de l'essai invalide : elle ne peut pas être dans le futur.",
        ["matarticle_existe"] = "Ce modèle figure déjà au catalogue pour ce fournisseur et ce type.",
        ["matarticle_inconnu"] = "Article introuvable : rien n'est changé.",
        ["matarticle_prix_droit"] = "Ajout d'un article réservé aux comptes qui voient les prix d'achat et marges.",
        ["matcmdligne_prix_droit"] = "Marge réservée aux comptes qui voient les prix d'achat et marges : laissez « Sans changement ».",
        // Script central 107 : droit sur les prix d'achat d'un compte éditeur
        ["compteprix_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["compteprix_inconnu"] = "Compte introuvable : rien n'est changé.",
        ["compteprix_role"] = "Ce droit ne concerne que les comptes éditeur.",
        ["compteprix_droit"] = "Seul un éditeur qui voit lui-même les prix d'achat peut changer ce droit.",
        ["compteprix_dernier"] = "Refusé : au moins un compte éditeur actif doit garder la vue des prix d'achat et marges.",
        ["matformule_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matformule_type"] = "Choisissez le type de formule dans la liste.",
        ["matformule_libelle"] = "Libellé invalide : de 2 à 80 caractères, sans balise (< >).",
        ["matformule_existe"] = "Une formule porte déjà ce libellé.",
        ["matformule_inconnu"] = "Formule introuvable : rien n'est changé.",
        ["matligne_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matligne_quantite"] = "Quantité invalide : de 1 à 20, ou 0 pour retirer l'article de la formule.",
        ["matligne_inconnu"] = "Formule introuvable : rien n'est changé.",
        ["matligne_article"] = "Choisissez un article du catalogue (un article retiré du catalogue ne s'ajoute plus).",
        ["matligne_absent"] = "Cet article n'est pas dans la formule : rien à retirer.",
        // Service matériel, lot 2 (script central 103) : commandes des officines
        ["matcmd_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmd_officine"] = "Choisissez une officine en service dans la liste (cherchez-la d'abord par son nom).",
        ["matcmd_mode"] = "Choisissez le mode de vente dans la liste.",
        ["matcmd_validite"] = "Date de validité invalide : d'aujourd'hui à un an au plus.",
        ["matcmd_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmd_fige"] = "Devis déjà accepté ou annulé : son mode et sa validité ne se modifient plus.",
        ["matcmdligne_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmdligne_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmdligne_fige"] = "Devis déjà accepté ou annulé : ses lignes ne se modifient plus. Annulez-le et refaites un devis.",
        ["matcmdligne_article"] = "Choisissez un article du catalogue (un article retiré du catalogue ne s'ajoute plus).",
        ["matcmdligne_quantite"] = "Quantité invalide : de 1 à 99, ou 0 pour retirer la ligne.",
        ["matcmdligne_marge"] = "Marge invalide : choisissez son type et donnez sa valeur (0 ou plus ; 1 000 % au plus), ou laissez les deux vides.",
        ["matcmdligne_absent"] = "Cet article n'est pas dans le devis : rien à retirer.",
        ["matcmdformule_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmdformule_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmdformule_fige"] = "Devis déjà accepté ou annulé : ses lignes ne se modifient plus.",
        ["matcmdformule_formule"] = "Formule refusée : elle doit être proposée, contenir au moins un article, et aucun de ses articles ne doit être retiré du catalogue.",
        ["matcmdformule_quantite"] = "Formule refusée : une ligne du devis dépasserait 99 articles.",
        ["matcmdinstall_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmdinstall_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmdinstall_fige"] = "Commande installée ou annulée : l'installation ne se modifie plus.",
        ["matcmdinstall_monteur"] = "Choisissez qui monte le matériel.",
        ["matcmdinstall_date"] = "Date prévue invalide : pas avant la création du devis, à deux ans au plus.",
        ["matcmdetape_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmdetape_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmdetape_etape"] = "Étape refusée : les étapes se suivent dans l'ordre. Rechargez la fiche pour voir l'étape en cours.",
        ["matcmdetape_date"] = "Date invalide : ni dans le futur, ni avant la date de l'étape précédente.",
        ["matcmdetape_vide"] = "Devis vide : ajoutez au moins une ligne avant de l'envoyer.",
        ["matcmdetape_perime"] = "Devis périmé à cette date : sa validité est dépassée. Annulez-le et refaites un devis.",
        ["matcmdetape_reglement"] = "Choisissez le mode de règlement.",
        ["matcmdetape_monteur"] = "Indiquez d'abord qui monte le matériel (rubrique « Installation »).",
        ["matcmdannul_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmdannul_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmdannul_etape"] = "Annulation refusée : la commande est déjà livrée, installée ou annulée.",
        ["matcmdannul_motif"] = "Motif invalide : de 3 à 300 caractères, sans balise (< >).",
        ["matcmdpiece_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matcmdpiece_inconnu"] = "Commande introuvable : rien n'est changé.",
        ["matcmdpiece_etape"] = "Pièce refusée : les pièces se suivent à partir du devis accepté, jamais sur une commande annulée.",
        ["matcmdpiece_type"] = "Choisissez un type de pièce de la liste (il dépend du mode de vente).",
        ["matcmdpiece_numero"] = "Numéro invalide : de 1 à 60 caractères, sans balise (< >).",
        ["matcmdpiece_date"] = "Date de la pièce invalide : ni dans le futur, ni de plus de deux ans.",
        ["matcmdpiece_montant"] = "Montant invalide : un nombre positif ou nul, deux décimales au plus.",
        ["matcmdpiece_etat"] = "État invalide : « dû » ou « reçu » pour un reversement, rien pour une facture.",
        ["matcmdpiece_absent"] = "Pièce introuvable : rien n'est changé.",
        ["matcmdpiece_existe"] = "Une pièce de ce type porte déjà ce numéro dans cette commande.",
        ["matparc_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matparc_inconnu"] = "Matériel introuvable : rien n'est changé.",
        ["matparc_officine"] = "Choisissez une officine en service.",
        ["matparc_modele"] = "Choisissez un modèle du référentiel des marques et modèles.",
        ["matparc_serie"] = "Numéro de série invalide : de 1 à 60 caractères, sans balise (< >).",
        ["matparc_doublon"] = "Ce numéro de série est déjà au parc pour ce modèle.",
        ["matparc_emplacement"] = "Emplacement invalide : 60 caractères au plus, sans balise (< >).",
        ["matparc_date"] = "Date de pose invalide : ni dans le futur, ni de plus de vingt ans.",
        ["matparc_garant"] = "Choisissez qui doit la garantie au pharmacien.",
        ["matparc_garantie"] = "Durée de garantie invalide : de 0 à 120 mois.",
        ["matparc_fournisseur"] = "Choisissez le fournisseur : il est obligatoire quand il doit la garantie au pharmacien.",
        ["matparc_article"] = "L'article du catalogue doit être du même modèle.",
        ["matparc_commande"] = "Commande refusée : elle doit être livrée, de la même officine, et ne change plus une fois le matériel posé.",
        // Script central 106 : interventions
        ["matinter_refuse"] = "Refusé : action non permise.",
        ["matinter_inconnu"] = "Intervention introuvable : rien n'est changé.",
        ["matinter_officine"] = "Choisissez une officine en service.",
        ["matinter_parc"] = "Matériel refusé : il doit être au parc de cette officine et non retiré ; un remplacement porte sur un ordinateur, et le nouveau n'est pas l'ancien.",
        ["matinter_nature"] = "Choisissez la nature de l'intervention.",
        ["matinter_description"] = "Description invalide : de 3 à 500 caractères, sans balise (< >).",
        ["matinter_contact"] = "Contact invalide : de 2 à 120 caractères, sans balise (< >).",
        ["matinter_technicien"] = "Choisissez un compte technicien actif.",
        ["matinter_note"] = "Note invalide : 300 caractères au plus, sans balise (< >).",
        ["matinter_motif"] = "Motif invalide : de 3 à 300 caractères, sans balise (< >).",
        ["matinter_constat"] = "Constat invalide : de 3 à 500 caractères, sans balise (< >).",
        ["matinter_travail"] = "Travail fait invalide : de 3 à 500 caractères, sans balise (< >).",
        ["matinter_piece"] = "Pièce changée invalide : de 2 à 120 caractères, sans balise (< >).",
        ["matinter_duree"] = "Durée invalide : de 1 à 1 440 minutes.",
        ["matinter_essais"] = "Essai inconnu : choisissez dans la liste.",
        ["matinter_etape"] = "Action impossible à ce statut de l'intervention.",
        ["matinter_fournisseur"] = "Renvoi impossible : aucun fournisseur n'est noté pour ce matériel au parc installé.",
        ["matinter_fige"] = "Intervention terminée ou annulée : elle ne change plus.",
        ["matinter_engagement"] = "Ce technicien n'a pas accepté la version en vigueur de l'engagement de confidentialité : aucune intervention ne peut lui être affectée.",
        // Script central 132 : engagement de confidentialité du technicien
        ["engagement_societe"] = "Société obligatoire : 2 à 120 caractères, sans < > [ ] (écrivez « Indépendant » si vous n'en avez pas).",
        ["engagement_case"] = "Cochez « J'ai lu et j'accepte cet engagement » pour l'accepter.",
        ["engagement_version"] = "Une autre version de l'engagement est en vigueur : relisez-la avant de l'accepter.",
        ["engagement_texte_change"] = "Le texte affiché a changé entre-temps : relisez-le, puis acceptez-le de nouveau.",
        ["engagement_aucune"] = "Aucun engagement n'est publié : prévenez l'éditeur.",
        ["engagement_refuse"] = "Engagement non enregistré : réessayez ou prévenez l'éditeur.",
        // Script central 108 : demandes de devis des officines
        ["matdemande_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matdemande_inconnu"] = "Demande introuvable : rien n'est changé.",
        ["matdemande_fige"] = "Demande déjà traitée (devis créé ou classée sans suite) : elle ne change plus.",
        ["matdemande_mode"] = "Choisissez le mode de vente du devis : revente ou mise en relation.",
        ["matdemande_validite"] = "Date de validité du devis : d'aujourd'hui à un an au plus.",
        ["matdemande_offre"] = "Une formule ou un matériel demandé n'est plus proposé aux officines : créez le devis à la main dans « Commandes et devis » ou classez la demande.",
        ["matdemande_quantite"] = "Une ligne du devis dépasserait 99 articles : créez le devis à la main dans « Commandes et devis ».",
        ["matdemande_motif"] = "Motif de 3 à 300 caractères, sans < ni >.",
        ["matinterfin_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matinterfin_inconnu"] = "Intervention introuvable : rien n'est changé.",
        ["matinterfin_etape"] = "Fin impossible : l'intervention doit être prise en charge (pas chez le fournisseur, ni déjà finie).",
        ["matinterfin_rapport"] = "Fin impossible : le rapport doit être rempli et le travail marqué fini.",
        ["matinterfin_installes"] = "Fin impossible : nos logiciels ne sont pas notés installés sur le nouvel ordinateur.",
        ["matinterfin_retires"] = "Fin impossible : nos logiciels ne sont pas notés retirés de l'ancien ordinateur.",
        ["matinterfin_ancien"] = "Fin impossible : retirez d'abord l'ancien ordinateur au parc installé (état « Retiré »).",
        ["matinterfin_nouveau"] = "Fin impossible : choisissez le nouvel ordinateur, ajouté au parc de l'officine.",
        ["matparcservice_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matparcservice_inconnu"] = "Matériel introuvable : rien n'est changé.",
        ["matparcservice_retire"] = "Matériel retiré : sa mise en service ne se modifie plus.",
        ["matparcservice_date"] = "Date de mise en service invalide : ni dans le futur, ni avant la pose.",
        ["matparcservice_technicien"] = "Technicien invalide : de 2 à 80 caractères, sans balise (< >).",
        ["matparcservice_essais"] = "Choisissez les essais dans la liste.",
        ["matparcservice_note"] = "Note invalide : 300 caractères au plus, sans balise (< >).",
        ["matparcetat_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["matparcetat_inconnu"] = "Matériel introuvable : rien n'est changé.",
        ["matparcetat_etat"] = "Choisissez un nouvel état, différent de l'état actuel.",
        ["matparcetat_fige"] = "Matériel retiré : le retrait est définitif.",
        ["matparcetat_date"] = "Date de retrait invalide : obligatoire, ni dans le futur, ni avant la pose.",
        ["patientsignal_refuse"] = "Refusé : décision réservée à l'éditeur.",
        ["patientsignal_format"] = "Choisissez « confirmer » ou « infirmer » et motivez la décision (3 à 500 caractères sur une ligne, sans balise < >).",
        ["patientsignal_inconnu"] = "Signalement introuvable.",
        ["patientsignal_deja"] = "Ce signalement a déjà été décidé : rien n'est changé.",
        ["patientrecours_refuse"] = "Refusé : décision réservée à l'éditeur.",
        ["patientrecours_format"] = "Choisissez « accepter » ou « rejeter » et rédigez la réponse motivée (3 à 500 caractères sur une ligne, sans balise < >).",
        ["patientrecours_inconnu"] = "Recours introuvable.",
        ["patientrecours_deja"] = "Ce recours a déjà été tranché : rien n'est changé.",
        ["vitrineferie_refuse"] = "Refusé : jours fériés réservés à l'éditeur.",
        ["vitrineferie_jour"] = "Jour invalide : choisissez une date à venir, dans les trois ans (AAAA-MM-JJ).",
        ["vitrineferie_libelle"] = "Libellés invalides : de 1 à 100 caractères sur une ligne, sans balise (< >), dans les trois langues.",
        ["vitrineferie_existe"] = "Ce jour est déjà dans la liste : rien n'est changé.",
        ["vitrineferie_inconnu"] = "Ce jour n'est plus dans la liste : rien n'est changé.",
        // Version légère (scripts centraux 110 et 111), éditeur : un message par statut de la base
        ["legere_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["legere_motif"] = "Motif obligatoire : de 5 à 300 caractères (noté au journal de sécurité).",
        ["legere_agrement"] = "N° d'agrément invalide : de 3 à 40 caractères, sur une ligne.",
        ["legere_agrement_pris"] = "Ce n° d'agrément est déjà celui d'une autre officine (espaces et majuscules ignorés) : vérifiez-le auprès de l'officine.",
        ["legere_rappel"] = "Cochez la case : vous avez rappelé l'officine au numéro officiel et vérifié son agrément.",
        ["legere_nom"] = "Nom de l'officine : de 1 à 200 caractères.",
        ["legere_adresse"] = "Adresse de l'officine : de 5 à 300 caractères.",
        ["legere_telephone"] = "Téléphone de l'officine : de 8 à 15 chiffres, « + » permis au début.",
        ["legere_wilaya"] = "Choisissez la wilaya de l'officine.",
        ["legere_commune"] = "Choisissez une commune de la wilaya choisie.",
        ["legere_identifiant"] = "Identifiant du compte : de 3 à 60 caractères (minuscules, chiffres, point, tiret, tiret bas), commençant par une lettre ou un chiffre.",
        ["legere_existe"] = "Cet identifiant est déjà pris, ou le n° d'agrément vient d'être enregistré pour une autre officine : rien n'est créé.",
        ["legere_nom_titulaire"] = "Nom du titulaire : de 1 à 120 caractères.",
        ["legere_email"] = "E-mail du titulaire obligatoire et valide (254 caractères au plus) : les avis de la version légère y partent.",
        ["legere_telephone_titulaire"] = "Téléphone du titulaire (facultatif) : de 8 à 15 chiffres, « + » permis au début.",
        ["legere_pas_active"] = "Passage impossible : seule une officine légère ACTIVE se prépare (ni suspendue, ni résiliée, ni déjà équipée).",
        ["legere_aucune"] = "Aucune préparation en cours pour cette officine : rien à annuler.",
        ["legere_autorite"] = "Code d'activation impossible : l'autorité des certificats n'est pas lue par ces écrans (réglage du serveur central).",
        ["legere_inconnue"] = "Officine introuvable : rien n'est changé.",
        ["legere_resiliee"] = "Officine résiliée : elle ne change plus (la résiliation est définitive).",
        ["legere_inchange"] = "Rien n'a changé : la valeur choisie est déjà la valeur actuelle. Le code n'a pas été utilisé.",
        ["legere_etat"] = "Choisissez un état : active, suspendue ou résiliée.",
        ["legere_service"] = "Service inconnu : choisissez-le dans la liste.",
        // Sous-lot 1f (script central 113) : premières demandes d'adhésion
        ["legere_demande_inconnue"] = "Demande introuvable (effacée ?) : rien n'est créé.",
        ["legere_demande_traitee"] = "Cette demande est déjà traitée : rien n'est créé.",
        ["legere_demande_formule"] = "Cette demande porte sur la version complète : elle ne crée pas d'officine légère.",
        ["demande_refuse"] = "Refusé : action réservée à l'éditeur.",
        ["demande_motif"] = "Motif obligatoire : de 5 à 300 caractères (noté au journal de sécurité).",
        ["demande_email"] = "Adresse e-mail du pharmacien invalide (254 caractères au plus).",
        ["demande_indice"] = "Adresse e-mail du pharmacien invalide.",
        ["demande_format"] = "Le lien n'a pas pu être préparé : réessayez.",
        ["demande_sans_cle"] = "Aucune clé de l'éditeur pour les photos d'agrément : créez-la d'abord à la console du central (--demande-cle generer).",
        ["demande_sans_adresse"] = "Adresse de la page publique de demande absente (réglage Ecrans:AdresseDemande, en https) : aucun lien ne peut être envoyé.",
        ["demande_inconnu"] = "Lien introuvable : rien n'est changé.",
        ["demande_deja_utilise"] = "Ce lien a déjà servi : il ne s'annule plus (la demande reçue se traite dans la liste).",
        ["demande_deja_annule"] = "Ce lien est déjà annulé.",
        ["demande_inconnue"] = "Demande introuvable (effacée ?) : rien n'est changé.",
        ["demande_deja_traitee"] = "Cette demande est déjà traitée : la décision ne change plus.",
        ["demande_decision"] = "Choisissez une décision : « Refusée », ou « Suite commerciale » pour la version complète seulement ; la version légère s'accepte par « Créer l'officine légère depuis la demande ».",
        ["demande_sans_piece"] = "Aucune photo de l'agrément pour cette demande (effacée ?).",
        ["demande_quoi"] = "Choisissez ce qui est effacé : la photo seule ou la demande entière.",
        ["demande_cle_absente"] = "Photo illisible ici : la clé privée de l'éditeur est absente du dossier des clés de ces écrans (ou n'est pas la bonne).",
        ["demande_illisible"] = "Photo illisible : l'enveloppe est abîmée ou ne s'ouvre pas avec la clé de l'éditeur. Rien n'est affiché.",
        ["demande_type_refuse"] = "Photo refusée à l'affichage : ce n'est pas une image JPEG ou PNG propre. Rien n'est affiché.",
        ["relation_refuse"] = "Action impossible : cette officine n'est pas une officine légère de votre compte.",
        ["relation_service"] = "Le service « Échanges entre officines » est fermé pour votre officine : la demande ne peut pas être acceptée.",
        ["relation_inconnue"] = "Mise en relation introuvable : rien n'est changé.",
        ["relation_fige"] = "Cette mise en relation a déjà changé (répondue ou retirée) : la liste est à jour.",
        ["relation_choix"] = "Choisissez : accepter ou refuser.",
        // Script central 122 (H2-2) : réponse du titulaire léger à une demande de produit
        ["demande_recue_refuse"] = "Action impossible : cette officine n'est pas une officine légère de votre compte.",
        ["demande_recue_service"] = "Le service « Échanges entre officines » est fermé pour votre officine : la demande ne peut pas recevoir de réponse.",
        ["demande_recue_inconnue"] = "Demande introuvable : rien n'est changé.",
        ["demande_recue_expiree"] = "Cette demande a expiré (24 heures sans réponse) : le confrère le voit sur son poste.",
        ["demande_recue_fige"] = "Cette demande a déjà changé (répondue ou annulée par le confrère) : la liste est à jour.",
        ["demande_recue_relation"] = "La mise en relation avec ce confrère n'est plus acceptée : la demande ne peut pas recevoir de réponse.",
        ["demande_recue_choix"] = "Choisissez : accepter ou refuser.",
        ["demande_recue_raison"] = "Choisissez une raison de refus ; pour « Autre », écrivez-la en 3 à 200 caractères, sans balise.",
        ["demande_recue_quantites"] = "Quantités à revoir : pour chaque produit, de 0 à la quantité demandée, et au moins une boîte en tout.",
        ["echange_inconnu"] = "Échange introuvable dans le registre de cette officine.",
        ["demande_recue_lots"] = "Remise à revoir : pour chaque produit accordé, un n° de lot (40 caractères au plus) et une péremption à venir.",
        ["demande_recue_prix"] = "Prix à revoir : pour chaque produit accordé, un prix par boîte de 0,01 à 999 999,99 DA (deux décimales au plus).",
        // Script central 124 (H2-4) : règlements et échanges hors demande d'une officine légère
        ["reglement_legere_refuse"] = "Action impossible : cette officine n'est pas une officine légère de votre compte.",
        ["reglement_legere_service"] = "Le service « Échanges entre officines » est fermé pour votre officine : rien n'est enregistré.",
        ["reglement_legere_relation"] = "Choisissez un confrère relié à votre officine (mise en relation acceptée).",
        ["reglement_legere_sens"] = "Choisissez le sens : reçu du confrère ou versé au confrère.",
        ["reglement_legere_mode"] = "Choisissez le mode : espèces, chèque, virement ou autre.",
        ["reglement_legere_montant"] = "Montant à revoir : de 0,01 à 100 000 000 DA, deux décimales au plus.",
        ["reglement_legere_reference"] = "Référence à revoir : 100 caractères au plus, sans balise.",
        ["reglement_legere_double"] = "Ce confrère a déjà annoncé ce règlement (même sens, même montant) : confirmez-le dans la liste au lieu de le déclarer.",
        ["reglement_legere_inconnu"] = "Mouvement introuvable : rien n'est changé.",
        ["reglement_legere_fige"] = "Ce mouvement a déjà reçu une réponse (confirmé, contesté ou annulé) : la liste est à jour.",
        ["reglement_legere_decision"] = "Action impossible sur ce mouvement : vous confirmez ou contestez ce que le confrère annonce, vous annulez ce que vous avez déclaré.",
        ["reglement_legere_raison"] = "Écrivez la raison de la contestation en 3 à 300 caractères, sans balise.",
        // H2-5 (script central 126) : demandes envoyées par une officine légère
        ["demande_envoyee_refuse"] = "Action impossible : cette officine n'est pas une officine légère de votre compte.",
        ["demande_envoyee_service"] = "Le service « Échanges entre officines » est fermé pour votre officine : aucune demande ne peut partir.",
        ["demande_envoyee_destinataire"] = "Choisissez un confrère relié à votre officine (officine équipée).",
        ["demande_envoyee_relation"] = "Ce confrère n'est pas relié à votre officine (mise en relation acceptée exigée).",
        ["demande_envoyee_lignes"] = "Choisissez de 1 à 20 produits différents dans la liste, de 1 à 999 boîtes chacun.",
        ["demande_envoyee_quantites"] = "Indiquez pour chaque produit un nombre de boîtes entre 1 et 999.",
        ["demande_envoyee_psychotrope"] = "Psychotropes et stupéfiants ne se demandent jamais à un confrère depuis la version légère : retirez ce produit.",
        ["demande_envoyee_retire"] = "Un produit est retiré du marché : il ne se demande pas.",
        ["demande_envoyee_patient"] = "Indiquez si le patient attend ou reviendra.",
        ["demande_envoyee_limite"] = "30 demandes envoyées aujourd'hui : c'est le maximum par jour.",
        ["demande_envoyee_ouvertes"] = "20 demandes sont déjà en cours chez ce confrère : attendez ses réponses.",
        ["demande_envoyee_inconnue"] = "Demande introuvable.",
        ["demande_envoyee_fige"] = "Cette demande ne peut plus changer (déjà close, ou pas encore remise par le confrère).",
        ["demande_envoyee_raison"] = "Écrivez la raison de l'annulation en 3 à 200 caractères, sans balise.",
        // Lot 6 H2-0 (script central 125) : référentiel des produits au central (éditeur)
        ["produits_inconnu"] = "Fichier de nomenclature introuvable : choisissez un fichier de la liste.",
        ["produits_illisible"] = "Ce fichier n'est pas un classeur de nomenclature lisible (aucune feuille reconnue) : rien n'est chargé.",
        ["produits_vide"] = "Aucune ligne de nomenclature dans ce fichier (ou plus de 100 000) : rien n'est chargé.",
        ["produits_situation"] = "Une ligne du fichier a une situation inconnue : rien n'est chargé.",
        ["produits_refuse"] = "Chargement impossible : rien n'est chargé.",
        ["invitation_inconnu"] = "Invitation introuvable : choisissez-la dans la liste.",
        ["invitation_etat"] = "Choisissez « Prise en charge » ou « Écartée ».",
        ["invitation_raison"] = "Indiquez la raison de la mise à l'écart (3 à 200 caractères).",
        ["invitation_deja"] = "Cette invitation a déjà été traitée.",
        ["invitation_refuse"] = "Action impossible sur cette invitation.",
        ["passage_refuse"] = "Demande impossible : cette officine n'est pas une officine légère de votre compte.",
        ["passage_resiliee"] = "Officine résiliée : la demande de démonstration n'est plus possible. Contactez l'éditeur.",
        ["passage_creneau"] = "Choisissez le moment qui vous convient pour être rappelé.",
        ["passage_message"] = "Message : 300 caractères au plus, sur une seule ligne.",
        ["passage_deja"] = "Une demande de démonstration est déjà en cours : l'éditeur vous rappelle.",
        ["passage_trop"] = "Vous avez déjà fait 3 demandes ces 30 derniers jours : l'éditeur vous rappelle.",
        ["passage_inconnue"] = "Demande de démonstration introuvable : rien n'est changé.",
        ["passage_deja_traitee"] = "Cette demande de démonstration est déjà traitée.",
        ["passage_texte"] = "Texte d'offre : 300 caractères au plus, sur une seule ligne.",
        ["passage_inchange"] = "Rien n'a changé : le texte d'offre est le même (aucun code consommé).",
        ["demande_inchange"] = "Rien n'a changé : aucun champ de la demande n'est différent (aucun code consommé).",
        ["demande_formule"] = "Choisissez la formule : version légère ou version complète.",
        ["demande_nom"] = "Nom de l'officine : de 2 à 120 caractères, sans caractère invisible (copier-coller d'un autre document).",
        ["demande_adresse"] = "Adresse : de 5 à 300 caractères, sans caractère invisible (copier-coller d'un autre document).",
        ["demande_wilaya"] = "Choisissez la wilaya de l'officine.",
        ["demande_commune"] = "Choisissez une commune de la wilaya choisie.",
        ["demande_telephone"] = "Téléphone de l'officine : de 8 à 15 chiffres, « + » permis au début (espaces, points et tirets retirés).",
        ["demande_titulaire"] = "Nom du titulaire : de 2 à 120 caractères, sans caractère invisible (copier-coller d'un autre document).",
        ["demande_titulaire_telephone"] = "Téléphone du titulaire : vide, ou de 8 à 15 chiffres, « + » permis au début.",
        ["demande_agrement"] = "N° d'agrément : de 3 à 40 caractères, sans caractère invisible (copier-coller d'un autre document).",
    };

    /// <summary>
    /// Statuts d'un code de confirmation refusé par la base (script central 065 : « autre_action » en plus), qui ont leur propre message
    /// (clé de <see cref="Erreurs"/> du même nom) dans les écrans qui n'ont pas de message propre au statut.
    /// </summary>
    public static bool EstStatutCode([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? statut) => statut is "faux" or "autre_action" or "expire" or "epuise" or "aucun";

    /// <summary>Script central 040 : statut d'une ligne d'un fichier d'import, affiché dans l'aperçu (et par la console).</summary>
    public static readonly IReadOnlyDictionary<string, string> LignesImport = Pharma.Shared.ImportComptesCsv.LibellesStatuts;


    public static readonly Dictionary<string, string> Succes = new()
    {
        ["mdp"] = "Mot de passe changé.",
        ["code_envoye"] = "Code de confirmation envoyé : valable 5 minutes, usage unique.",
        ["certificat_revoque"] = "Certificat révoqué : refusé dès le prochain appel de l'officine.",
        ["serveur_revoque"] = "Certificats du serveur révoqués : refusés dès le prochain appel.",
        ["rattachee"] = "Officine rattachée à votre compte : tableau de bord et journal des accès.",
        ["ordre_envoye"] = "Ordre envoyé : l'officine le relève à son prochain passage (une minute environ) ; résultat ci-dessous.",
        ["reglages_envoyes"] = "Réglages proposés : chaque officine les relève, puis son titulaire les accepte ou les refuse sur le poste (24 heures) ; rien ne change avant. Suivi ci-dessous.",
        // Lot S7.6
        ["envoi_codes_enregistre"] = "Envoi des codes enregistré : appliqué aux prochains codes (dans 10 secondes au plus).",
        ["essai_envoye"] = "E-mail d'essai envoyé : vérifiez la boîte de réception (et les indésirables) de l'adresse saisie.",
        ["contact_modifie"] = "Contact du compte modifié (noté au journal de sécurité).",
        // Script central 038
        ["rattachement_retire"] = "Rattachement retiré : l'officine n'est plus accessible depuis votre compte ; ses ordres encore ouverts sont annulés.",
        // Script central 040
        ["inactivite_enregistree"] = "Déconnexion après inactivité enregistrée : appliquée dès la prochaine requête de chaque session.",
        ["duree_enregistree"] = "Durée de vie des mots de passe provisoires enregistrée : appliquée dès la prochaine connexion.",
        ["message_envoye"] = "Message envoyé : l'officine le relève à son prochain passage et l'affiche sur ses postes jusqu'à la date choisie (statut « Appliqué » = affiché).",
        // Script central 047
        ["charte_signee"] = "Charte signée pour cette officine : elle peut maintenant entrer dans les réseaux par défaut de son choix.",
        ["reseau_rejoint"] = "Adhésion enregistrée : l'officine est membre de ce réseau.",
        ["reseau_quitte"] = "Départ enregistré : l'officine n'est plus membre de ce réseau.",
        // Script central 049
        ["entraide_cree"] = "Réseau d'entraide créé : l'officine en est le premier membre. Invitez des confrères avec un code d'invitation.",
        ["entraide_demandee"] = "Demande d'entrée envoyée : elle aboutit quand tous les membres l'acceptent (7 jours au plus).",
        ["entraide_repondu"] = "Réponse enregistrée : la demande reste ouverte tant que tous les membres n'ont pas répondu.",
        ["entraide_acceptee"] = "Réponse enregistrée : tous les membres ont accepté, la pharmacie est entrée dans le réseau.",
        ["entraide_refusee"] = "Réponse enregistrée : la demande est refusée (un seul refus suffit).",
        ["entraide_invitation_creee"] = "Code d'invitation créé : copiez-le maintenant, il n'est affiché qu'une fois (7 jours, usage unique).",
        ["entraide_quitte"] = "Départ enregistré : l'officine n'est plus membre de ce réseau d'entraide.",
        ["entraide_dissous"] = "Départ enregistré : le réseau n'avait plus qu'un membre, il est dissous.",
        // Script central 051
        // Script central 052
        ["rs4_limites"] = "Limites enregistrées : elles s'appliquent aux prochaines recherches.",
        ["rs4_active"] = "Recherche dans les réseaux ACTIVÉE : les officines relevées par leur poste peuvent chercher dans leurs réseaux par défaut et d'entraide (limites par défaut ci-dessous).",
        ["rs4_desactive"] = "Recherche dans les réseaux désactivée : le serveur central refuse de nouveau toute recherche hors groupe du titulaire et les postes n'affichent plus rien.",
        ["nomrefuse_ajoute"] = "Nom ajouté : tout nouvel intitulé de réseau d'entraide qui le contient est refusé. Les réseaux existants ne changent pas.",
        ["nomrefuse_retire"] = "Nom retiré de la liste.",
        ["reference_publiee"] = "Nouvelle version de la référence publiée : les écarts des officines sont recomparés à leur prochain envoi ; les refus mémorisés tombent.",
        ["referentiel_propose"] = "Mise à jour proposée : l'officine la relève à son prochain passage ; son titulaire voit les changements et l'accepte ou la refuse sur le poste (24 heures).",
        // Script central 053
        ["vote_propose"] = "Vote ouvert pour 72 heures : chaque membre vote pour son officine ; seul le résultat sera publié.",
        ["vote_depose"] = "Bulletin enregistré (secret) : le résultat sera publié à la clôture du vote.",
        ["vote_reponse"] = "Réponse enregistrée : elle est lue par tous les membres avant de voter.",
        ["plainte_confirmee"] = "Plainte confirmée par les journaux du central : elle compte comme un signalement de la pharmacie visée.",
        ["plainte_infirmee"] = "Plainte infirmée : aucun des faits cités n'apparaît dans les journaux du central (30 derniers jours).",
        ["plainte_non_verifiable"] = "Plainte non vérifiable : aucun fait vérifiable n'a été cité.",
        ["dossierreseau_decide"] = "Décision enregistrée et notifiée à l'officine.",
        // Script central 060
        ["faute_ok"] = "Demande transmise à l'éditeur ; le vote ne s'ouvrira que si la faute est prouvée.",
        ["fautediteur_ok"] = "Décision enregistrée.",
        // Scripts centraux 063 et 064
        ["garde_ajoutee"] = "Garde inscrite au tableau : le titulaire de la pharmacie la confirme dans ses écrans (Gardes).",
        ["garde_retiree"] = "Garde retirée du tableau.",
        ["gardesresp_designe"] = "Responsable de zone désigné : il saisit le tableau de garde de sa zone.",
        ["gardesresp_retire"] = "Responsable retiré : il ne saisit plus le tableau de cette zone.",
        ["gardeconf_ok"] = "Garde confirmée : le poste de l'officine l'affiche comme confirmée.",
        ["gardeimport_depose"] = "Liste déposée : rien n'est publié tant que l'éditeur ne l'a pas contrôlée. Chaque ligne a son jugement ci-dessous.",
        ["gardeimport_publie"] = "Liste publiée : les lignes valides sont inscrites au tableau (chaque officine les confirme) ; les autres restent au lot avec leur motif.",
        ["gardeimport_rejete"] = "Liste rejetée : rien n'est inscrit au tableau.",
        // Scripts centraux 080 et 083 (éditeur) : Tracodex Qarib, vitrine publique
        ["vitrine_active"] = "Tracodex Qarib OUVERT : les officines publiées partent au prochain envoi (5 minutes au plus). Le réglage « Vitrine:Ouverte » du service public reste le second verrou.",
        ["vitrine_desactive"] = "Tracodex Qarib COUPÉ : le prochain envoi est « fermé », sans officine ni garde. Les trois conditions sont à lever de nouveau avant toute réouverture.",
        ["vitrine_mentions"] = "Mentions légales enregistrées : l'application les affiche à la prochaine publication de Tracodex Qarib (quelques minutes).",
        ["vitrine_diffusion"] = "Diffusion enregistrée : les postes la reçoivent à leur prochaine lecture de l'état de Tracodex Qarib ; l'affiche suit aussitôt.",
        ["vitrine_seuils"] = "Seuils enregistrés : ils s'appliquent au prochain calcul de l'instantané.",
        ["vitrine_exclue"] = "Officine exclue : elle quitte Tracodex Qarib au prochain envoi (son accord reste enregistré).",
        ["vitrine_levee"] = "Exclusion levée : l'officine revient au prochain envoi si elle remplit toutes les conditions.",
        ["vitrine_ferie_ajoute"] = "Jour férié ajouté : il part avec le prochain instantané.",
        ["patient_active"] = "Étape « ordonnance et réservation » OUVERTE. Second verrou : « Patient:Ouvert » du service patient.",
        ["patient_desactive_maintenance"] = "Étape COUPÉE pour maintenance : les cinq conditions restent levées, le code suffit pour rouvrir.",
        ["patient_desactive_conformite"] = "Étape COUPÉE pour conformité : les cinq conditions sont effacées, à revérifier avant de rouvrir.",
        ["patient_delais"] = "Délais et seuils enregistrés : ils s'appliquent aux prochains dossiers et calculs.",
        ["patient_charte"] = "Charte Qarib publiée : la nouvelle version est enregistrée en trois langues.",
        // Service matériel, lot 1 (script central 102)
        ["matfourn_cree"] = "Fournisseur créé.",
        ["matfourn_modifie"] = "Fournisseur enregistré.",
        ["matnote_ajoutee"] = "Note de suivi ajoutée.",
        ["matarticle_cree"] = "Article ajouté au catalogue.",
        ["matarticle_modifie"] = "Article enregistré.",
        ["matformule_creee"] = "Formule créée : composez-la avec les articles du catalogue.",
        ["matformule_modifiee"] = "Formule enregistrée.",
        ["matligne_enregistree"] = "Article enregistré dans la formule.",
        ["matligne_retiree"] = "Article retiré de la formule.",
        ["matcmd_cree"] = "Devis créé : ajoutez ses lignes.",
        ["matcmd_modifie"] = "Mode de vente et validité enregistrés.",
        ["matcmdligne_enregistree"] = "Ligne enregistrée dans le devis.",
        ["matcmdligne_retiree"] = "Ligne retirée du devis.",
        ["matcmdformule_ajoutee"] = "Formule dépliée dans le devis : une ligne par article.",
        ["matcmdinstall_enregistree"] = "Installation enregistrée.",
        ["matcmdetape_franchie"] = "Étape enregistrée.",
        ["matcmdannul_annulee"] = "Commande annulée.",
        ["matcmdpiece_enregistree"] = "Pièce enregistrée.",
        ["matparc_cree"] = "Matériel ajouté au parc : remplissez sa mise en service.",
        ["matparc_modifie"] = "Matériel enregistré.",
        ["matparcservice_enregistree"] = "Mise en service enregistrée.",
        ["matparcetat_change"] = "État enregistré.",
        ["compteprix_change"] = "Droit sur les prix d'achat enregistré.",
        ["engagement_accepte"] = "Engagement accepté : vos interventions sont ouvertes.",
        ["matinter_ouverte"] = "Intervention ouverte : affectez-la à un technicien.",
        ["matinter_affectee"] = "Intervention affectée.",
        ["matinter_renvoyee"] = "Renvoi au fournisseur noté.",
        ["matinter_renvoyee_hors_garantie"] = "Renvoi au fournisseur noté. Attention : la garantie du fournisseur est finie, le renvoi peut être payant.",
        ["matinter_revenue"] = "Retour du fournisseur noté : l'intervention est de nouveau prise en charge.",
        ["matinter_rapport"] = "Rapport enregistré.",
        ["matinter_nouveau"] = "Nouvel ordinateur noté.",
        ["matinter_terminee"] = "Intervention terminée.",
        ["matinter_annulee"] = "Intervention annulée.",
        ["matdemande_devis"] = "Devis brouillon créé depuis la demande de l'officine : vérifiez-le puis envoyez-le.",
        ["matdemande_classee"] = "Demande classée sans suite : l'officine voit le motif.",
        ["patient_signalement_confirme"] = "Signalement confirmé : compte du patient bloqué pour la durée réglée, recours possible.",
        ["patient_signalement_infirme"] = "Signalement infirmé : compte rétabli, signalement compté contre l'officine.",
        ["patient_recours_accepte"] = "Recours accepté : sanction levée, le patient est informé avec votre réponse.",
        ["patient_recours_rejete"] = "Recours rejeté : le patient est informé avec votre réponse.",
        ["vitrine_ferie_retire"] = "Jour férié retiré : il part avec le prochain instantané.",
        // Version légère (scripts centraux 110 et 111)
        ["legere_mise_a_niveau_annulee"] = "Préparation annulée (notée au journal de sécurité) : les codes d'activation non utilisés ne valent plus.",
        ["legere_fiche_modifiee"] = "Fiche enregistrée : les anciennes valeurs sont gardées au journal de sécurité.",
        ["legere_etat_change"] = "État enregistré (noté au journal de sécurité).",
        ["legere_service_regle"] = "Interrupteur enregistré (noté au journal de sécurité). Un service n'est utilisable que si l'interrupteur général ET celui de l'officine sont ouverts.",
        ["legere_agrement_enregistre"] = "N° d'agrément enregistré (l'ancien est gardé au journal de sécurité).",
        ["legere_demande_creee"] = "Officine légère créée depuis la demande : la demande est close.",
        ["demande_lien_envoye"] = "Lien envoyé : deux courriels sont partis au pharmacien (le lien, puis le code). Le lien vaut 7 jours, pour une seule demande.",
        ["demande_lien_annule"] = "Lien annulé (noté au journal de sécurité) ; une demande déposée mais pas encore relevée est effacée au service patient.",
        ["demande_decidee"] = "Décision enregistrée (notée au journal de sécurité).",
        ["demande_piece_effacee"] = "Photo de l'agrément effacée (la demande reste).",
        ["demande_effacee"] = "Demande effacée, photo comprise (notée au journal de sécurité).",
        ["relation_acceptee"] = "Mise en relation acceptée (notée au journal de sécurité) : ce confrère peut maintenant vous demander des produits.",
        ["relation_refusee"] = "Demande de mise en relation refusée : le confrère le voit sur son poste.",
        ["demande_recue_acceptee"] = "Demande acceptée : le confrère voit sur son poste les boîtes que vous lui accordez.",
        ["demande_recue_refusee"] = "Demande refusée : le confrère voit la raison sur son poste.",
        ["demande_recue_remise"] = "Remise enregistrée : le confrère la voit sur son poste (réception pré-remplie) et l'échange entre à votre registre.",
        // Script central 124 (H2-4) : règlements et échanges hors demande
        ["reglement_legere_declare"] = "Règlement déclaré : il entre dans le solde quand le confrère le confirme sur son poste.",
        ["mouvement_legere_confirme"] = "Confirmé : le mouvement entre dans le solde, le confrère le voit sur son poste.",
        ["mouvement_legere_conteste"] = "Contesté : le mouvement reste hors du solde ; le confrère voit votre raison sur son poste.",
        ["mouvement_legere_annule"] = "Règlement annulé : il ne sera pas proposé au confrère.",
        ["relation_retiree"] = "Mise en relation retirée (notée au journal de sécurité) ; les demandes en cours avec ce confrère sont annulées.",
        ["passage_demandee"] = "Demande envoyée : l'éditeur vous rappelle pour convenir de la démonstration. Rien ne change pour votre officine.",
        ["passage_traitee"] = "Demande de démonstration traitée (notée au journal de sécurité).",
        ["demande_envoyee"] = "Demande envoyée : le confrère la reçoit sur son poste et vous répond avant 24 heures.",
        ["demande_envoyee_annulee"] = "Demande annulée : le confrère en est prévenu sur son poste.",
        ["demande_envoyee_recue"] = "Produits marqués reçus. Leur valeur entre au registre quand le confrère l'annonce (à confirmer dans « Règlements »).",
        ["produits_charge"] = "Référentiel des produits chargé (noté au journal de sécurité) : il remplace le précédent.",
        ["invitation_traitee"] = "Invitation prise en charge (notée au journal des accès) : créez l'officine légère après vos vérifications habituelles.",
        ["invitation_ecartee"] = "Invitation écartée (notée au journal des accès).",
        ["passage_offre"] = "Texte d'offre enregistré (noté au journal de sécurité) : il s'affiche aussitôt chez les titulaires des officines légères.",
        ["demande_modifiee"] = "Demande corrigée (notée au journal de sécurité) : la saisie d'origine du pharmacien reste gardée.",
        ["demande_piece_ouverte"] = "Photo de l'agrément déchiffrée en mémoire : visible 2 minutes, pour vous seul.",
    };

    public static string? Erreur(string? cle) => cle is not null && Erreurs.TryGetValue(cle, out var m) ? m : null;

    public static string? Reussite(string? cle) => cle is not null && Succes.TryGetValue(cle, out var m) ? m : null;
}

/// <summary>
/// Lot S7.4 : saisie du formulaire des réglages communs. Champs « r.&lt;clé&gt; » (vide = réglage non proposé) ; une clé hors de la liste
/// fermée est GARDÉE pour être refusée (hors_liste) ; une valeur qui n'est pas un entier rend la saisie illisible (hors_bornes).
/// </summary>
public static class SaisieReglages
{
    public const string Prefixe = "r.";

    public static (Dictionary<string, int> Valeurs, bool Illisible) Lire(IFormCollection formulaire)
    {
        var valeurs = new Dictionary<string, int>(StringComparer.Ordinal);
        var illisible = false;
        foreach (var (nom, v) in formulaire.Where(f => f.Key.StartsWith(Prefixe, StringComparison.Ordinal)).Take(30))
        {
            var texte = v.ToString().Trim();
            if (texte.Length == 0) continue;
            var cle = nom[Prefixe.Length..];
            if (cle.Length is 0 or > 60) { illisible = true; continue; }
            if (int.TryParse(texte, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var n)) valeurs[cle] = n;
            else illisible = true;
        }
        // Maquette validée (lot S7.4) : un réglage choisi dans la liste et sa valeur
        if (formulaire["reglage"].ToString().Trim() is { Length: > 0 } choisi)
        {
            if (choisi.Length > 60) illisible = true;
            else if (int.TryParse(formulaire["valeur"].ToString().Trim(), System.Globalization.NumberStyles.AllowLeadingSign,
                         System.Globalization.CultureInfo.InvariantCulture, out var n)) valeurs[choisi] = n;
            else illisible = true;
        }
        return (valeurs, illisible);
    }

    /// <summary>Adresse de l'écran avec la saisie (réglages de la liste fermée et officines seulement) : « ?v=cle:120,cle:60&amp;o=uuid,uuid ».</summary>
    public static string Adresse(IReadOnlyDictionary<string, int> valeurs, IReadOnlyList<Guid> officines)
    {
        var v = string.Join(',', Pharma.Domain.Reglages.ReglagesCommuns.Liste.Where(r => valeurs.ContainsKey(r.Cle))
            .Select(r => $"{r.Cle}:{valeurs[r.Cle].ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
        var o = string.Join(',', officines.Take(50));
        var parties = new[] { v.Length > 0 ? "v=" + v : null, o.Length > 0 ? "o=" + o : null }.Where(x => x is not null);
        var q = string.Join('&', parties);
        return "/mes-officines/reglages" + (q.Length > 0 ? "?" + q : "");
    }

    /// <summary>Saisie relue depuis l'adresse (« v ») : seulement les clés de la liste fermée, valeurs entières.</summary>
    public static Dictionary<string, int> Relire(string? v)
    {
        var valeurs = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var morceau in (v ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Take(20))
            if (morceau.Split(':') is [var cle, var n] && Pharma.Domain.Reglages.ReglagesCommuns.Trouver(cle) is not null
                && int.TryParse(n, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out var e))
                valeurs[cle] = e;
        return valeurs;
    }

    /// <summary>Officines relues depuis l'adresse (« o »).</summary>
    public static HashSet<Guid> Officines(string? o) =>
        (o ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Take(50).Select(x => Guid.TryParseExact(x, "D", out var g) ? g : Guid.Empty)
            .Where(g => g != Guid.Empty).ToHashSet();
}

/// <summary>Certificat PUBLIC de l'autorité (autorite.crt) : début de son empreinte épinglé dans chaque code d'activation. Jamais la clé.</summary>
public sealed class EpinglageAutorite(string chemin)
{
    public string? Empreinte()
    {
        if (!File.Exists(chemin)) return null;
        using var racine = X509Certificate2.CreateFromPem(File.ReadAllText(chemin));
        return Convert.ToHexStringLower(SHA256.HashData(racine.RawData));
    }
}

/// <summary>
/// Actions des écrans : formulaires classiques (POST, jeton anti-falsification vérifié par ASP.NET Core), puis redirection.
/// Aucune route de l'API des officines : ce serveur ne sert que des pages.
/// </summary>
public static class ActionsEcrans
{
    // Empreinte factice (tirée au démarrage) : vérifiée quand le compte est inconnu ou bloqué, pour une durée de réponse identique
    private static readonly string BcryptFactice = BCrypt.Net.BCrypt.HashPassword(Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)), ComptesDistants.CoutBcrypt);

    /// <summary>Cookie de l'identifiant réaffiché après un refus de connexion (lot 6 de la refonte du central).</summary>
    public const string CookieIdentifiant = "saisie_identifiant";
    public static readonly CookieOptions OptionsCookieIdentifiant = new()
    {
        HttpOnly = true, Secure = true, SameSite = SameSiteMode.Strict, Path = "/connexion", MaxAge = TimeSpan.FromMinutes(5), IsEssential = true,
    };

    public static void Mapper(WebApplication app)
    {
        // Jeton anti-falsification exigé pour TOUTES les actions (2026-11-21, script central 040 : constaté qu'une action qui lit le
        // formulaire elle-même, sans paramètre [FromForm], n'était pas vérifiée ; le cookie SameSite=Strict limitait déjà le risque)
        var g = app.MapGroup("/actions").WithMetadata(new Microsoft.AspNetCore.Antiforgery.RequireAntiforgeryTokenAttribute());
        // Saisie gardée (revue I7) : après un refus ou « Envoyer un code », la saisie du formulaire reste côté serveur (référence « s » dans l'adresse)
        g.AddEndpointFilter(GarderSaisieAsync);

        g.MapPost("/connexion", async ([FromForm] string? identifiant, [FromForm(Name = "mot_de_passe")] string? motDePasse, HttpContext ctx,
            DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes envoi, ILoggerFactory journaux) =>
        {
            var ct = ctx.RequestAborted;
            var id = ComptesDistants.NormaliserIdentifiant(identifiant);
            (Guid? Compte, string? Empreinte) compte = ComptesDistants.IdentifiantValide(id) ? await depot.DebutConnexionAsync(id!, ct) : (null, null);
            // Toujours une vérification BCrypt (empreinte factice si le compte est inconnu ou bloqué) : même durée de réponse
            var reussi = BCrypt.Net.BCrypt.Verify(motDePasse ?? "", compte.Empreinte ?? BcryptFactice) && compte.Empreinte is not null;
            var jeton = Jetons.Nouveau();
            var statut = await depot.FinConnexionAsync(compte.Compte, reussi, reussi ? Jetons.Empreinte(jeton) : null, ct);
            // Script central 040 : mot de passe juste mais provisoire non utilisé dans sa durée de vie (jamais dit pour un mot de passe faux)
            // Refonte du central, lot 6 (saisie gardée) : après un refus, l'identifiant (jamais le mot de passe) est réaffiché ; il passe par un
            // cookie de 5 minutes limité à la page de connexion (HttpOnly, Secure, SameSite=Strict), jamais par l'adresse
            if (statut is "provisoire_expire" or not "code_attendu")
            {
                if (ComptesDistants.IdentifiantValide(id)) ctx.Response.Cookies.Append(CookieIdentifiant, id!, OptionsCookieIdentifiant);
                return Results.Redirect(statut == "provisoire_expire" ? "/connexion?erreur=provisoire_expire" : "/connexion?erreur=identifiants");
            }
            ctx.Response.Cookies.Delete(CookieIdentifiant, OptionsCookieIdentifiant);
            Jetons.Poser(ctx.Response, jeton);
            var envoye = await EnvoyerCodeAsync(depot, codes, envoi, Jetons.Empreinte(jeton), ActionsCode.Connexion, null, journaux, ct);
            return Results.Redirect(envoye is null ? "/code" : $"/code?erreur={envoye}");
        }).RequireRateLimiting("connexion");

        g.MapPost("/renvoyer-code", async (HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes envoi, ILoggerFactory journaux) =>
        {
            var erreur = await EnvoyerCodeAsync(depot, codes, envoi, ctx.EmpreinteJeton()!, ActionsCode.Connexion, null, journaux, ctx.RequestAborted);
            return Results.Redirect(erreur is null ? "/code?ok=code_envoye" : $"/code?erreur={erreur}");
        }).RequireRateLimiting("code");

        g.MapPost("/code", async ([FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var nouveau = Jetons.Nouveau();
            var (statut, etape) = await depot.ValiderCodeConnexionAsync(ctx.EmpreinteJeton()!, codes.Empreinte("connexion", code), Jetons.Empreinte(nouveau), ctx.RequestAborted);
            switch (statut)
            {
                case "ok":
                    Jetons.Poser(ctx.Response, nouveau);
                    return Results.Redirect(etape == "mot_de_passe" ? "/mot-de-passe" : ControleAcces.Accueil(ctx.Session()!));
                case "faux": return Results.Redirect("/code?erreur=code_faux");
                case "expire": return Results.Redirect("/code?erreur=code_expire");
                case "aucun": return Results.Redirect("/code?erreur=code_absent");
                default:
                    Jetons.Retirer(ctx.Response);
                    return Results.Redirect("/connexion?erreur=code_epuise");
            }
        }).RequireRateLimiting("code");

        g.MapPost("/mot-de-passe", async ([FromForm] string? actuel, [FromForm] string? nouveau, [FromForm] string? confirmation, HttpContext ctx, DepotEcrans depot) =>
        {
            var session = ctx.Session()!;
            var ct = ctx.RequestAborted;
            var (_, empreinte) = await depot.DebutConnexionAsync(session.Identifiant, ct);
            if (empreinte is null || !BCrypt.Net.BCrypt.Verify(actuel ?? "", empreinte)) return Results.Redirect("/mot-de-passe?erreur=mdp_actuel");
            if (nouveau != confirmation) return Results.Redirect("/mot-de-passe?erreur=mdp_confirmation");
            if (ComptesDistants.RefusMotDePasse(nouveau, session.Identifiant) is not null) return Results.Redirect("/mot-de-passe?erreur=regle");
            if (BCrypt.Net.BCrypt.Verify(nouveau!, empreinte)) return Results.Redirect("/mot-de-passe?erreur=mdp_identique");
            var statut = await depot.ChangerMotDePasseAsync(ctx.EmpreinteJeton()!, BCrypt.Net.BCrypt.HashPassword(nouveau, ComptesDistants.CoutBcrypt), ct);
            return Results.Redirect(statut == "ok" ? ControleAcces.Accueil(session) + "?ok=mdp" : "/connexion?erreur=session");
        }).RequireRateLimiting("code");

        // Script central 040 : motif « inactivite » quand la page se ferme d'elle-même (échéance d'inactivité atteinte) : message à la
        // connexion ; permise sans session (la base a pu fermer la session juste avant)
        g.MapPost("/deconnexion", async ([FromForm] string? motif, HttpContext ctx, DepotEcrans depot) =>
        {
            // Script central 042 : le motif part à la base, qui ne retient « inactivite » que si elle la constate (journal des accès)
            if (ctx.EmpreinteJeton() is { } e) await depot.DeconnexionAsync(e, motif == "inactivite" ? "inactivite" : null, ctx.RequestAborted);
            Jetons.Retirer(ctx.Response);
            return Results.Redirect(motif == "inactivite" ? "/connexion?erreur=session_inactivite" : "/connexion");
        });

        g.MapPost("/theme", ([FromForm] string? theme, [FromForm] string? retour, HttpContext ctx) =>
        {
            if (theme is "clair" or "sombre") ctx.Response.Cookies.Append(Jetons.CookieTheme, theme, Jetons.Options());
            else ctx.Response.Cookies.Delete(Jetons.CookieTheme, Jetons.Options());
            return Results.Redirect(RetourLocal(retour, ctx.Session() is { } s ? ControleAcces.Accueil(s) : "/connexion"));
        });

        // Lot S7.2a : rattachement d'une officine au compte titulaire par un code (empreinte seule envoyée à la base ; refus comptés)
        g.MapPost("/rattacher", async ([FromForm] string? code, HttpContext ctx, DepotEcrans depot) =>
        {
            var (statut, officine) = await depot.RattacherAsync(ctx.EmpreinteJeton()!, ComptesDistants.EmpreinteCodeRattachement(code), ctx.RequestAborted);
            return statut == "ok" && officine is not null
                ? Results.Redirect($"/mes-officines/{officine}?ok=rattachee")
                : Results.Redirect($"/rattacher?erreur={(statut == "trop_d_essais" ? "trop_d_essais" : Cle("rattachement_" + statut))}");
        }).RequireRateLimiting("code");

        // Lot S7.3 : ordre à distance du titulaire (liste fermée, droit « ordres » accordé au poste, code de confirmation à usage unique)
        g.MapPost("/mes-officines/{officine:guid}/ordre", async (Guid officine, [FromForm] string? type, [FromForm] string? code, HttpContext ctx,
            DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var statut = await depot.CreerOrdreTitulaireAsync(ctx.EmpreinteJeton()!, officine, type, codes.EmpreinteAction(ActionsCode.Ordre, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"/mes-officines/{officine}/ordres?ok=ordre_envoye"
                : $"/mes-officines/{officine}/ordres?erreur={(Messages.Erreurs.ContainsKey("ordre_" + statut) ? "ordre_" + statut : Cle(statut))}");
        }).RequireRateLimiting("code");

        // Lot S7.4 : réglages communs envoyés à une ou plusieurs officines (liste fermée contrôlée ici puis par la base, droit « ordres »
        // sur chacune, tout ou rien, code de confirmation). Après un refus, la saisie revient dans l'adresse (nombres et identifiants seulement).
        g.MapPost("/mes-officines/reglages", async (HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var formulaire = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var (valeurs, illisible) = SaisieReglages.Lire(formulaire);
            var officines = formulaire["officine"].Select(o => Guid.TryParseExact(o, "D", out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty)
                .Distinct().Take(51).ToList();
            var retour = SaisieReglages.Adresse(valeurs, officines);
            string statut;
            if (illisible) statut = "hors_bornes";
            else if (Pharma.Domain.Reglages.ReglagesCommuns.Controler(valeurs).Code is { } refus) statut = refus;
            else if (officines.Count == 0) statut = "aucune_officine";
            else
            {
                var r = await depot.EnvoyerReglagesAsync(ctx.EmpreinteJeton()!, officines, Pharma.Domain.Reglages.ReglagesCommuns.Json(valeurs),
                    codes.EmpreinteAction(ActionsCode.Reglages, formulaire["code"].ToString()), ctx.RequestAborted);
                if (r.Statut == "ok") return Results.Redirect($"/mes-officines/reglages?ok=reglages_envoyes&n={r.Ordres}");
                statut = r.Statut;
            }
            var cle = Messages.Erreurs.ContainsKey("reglages_" + statut) ? "reglages_" + statut : Messages.Erreurs.ContainsKey(statut) ? statut : "reglages_refuse";
            return Results.Redirect($"{retour}{(retour.Contains('?') ? '&' : '?')}erreur={cle}");
        }).RequireRateLimiting("code");

        // Script central 038 : retrait d'un rattachement par le titulaire lui-même (nom de l'officine ressaisi, code de confirmation)
        g.MapPost("/mes-officines/{officine:guid}/retrait", async (Guid officine, [FromForm] string? confirmation, [FromForm] string? code, HttpContext ctx,
            DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var (statut, _) = await depot.RetirerRattachementAsync(ctx.EmpreinteJeton()!, officine, confirmation, codes.EmpreinteAction(ActionsCode.Retrait, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? "/mes-officines?ok=rattachement_retire"
                : $"/mes-officines/{officine}/retirer?erreur={(Messages.Erreurs.ContainsKey("retrait_" + statut) ? "retrait_" + statut : Cle(statut))}");
        }).RequireRateLimiting("code");

        // Script central 038 : message à afficher sur les postes (texte simple contrôlé ici, puis par la base, puis par le poste ; droit
        // « ordres », code de confirmation). Après un refus, la saisie ne revient PAS dans l'adresse (texte libre : jamais dans une adresse).
        g.MapPost("/mes-officines/{officine:guid}/message", async (Guid officine, [FromForm] string? texte, [FromForm] string? jours, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var page = $"/mes-officines/{officine}/ordres";
            var t = (texte ?? "").Trim();
            string statut;
            if (!int.TryParse(jours, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var j)
                || !Pharma.Domain.Reglages.MessagePostes.JoursValides(j))
                statut = "duree";
            else if (Pharma.Domain.Reglages.MessagePostes.ControlerTexte(t) is { } refus) statut = refus;
            else statut = await depot.EnvoyerMessageAsync(ctx.EmpreinteJeton()!, officine, t, j, codes.EmpreinteAction(ActionsCode.Ordre, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"{page}?ok=message_envoye"
                : $"{page}?erreur={(Messages.Erreurs.ContainsKey("message_" + statut) ? "message_" + statut : Cle(statut))}");
        }).RequireRateLimiting("code");

        // Script central 047 (réseau RS3a) : signature de la charte (version lue, case cochée), adhésion et départ d'un réseau par défaut
        // (niveau dans une liste fermée) ; droit « ordres », code de confirmation ; contrôles par la base avant le code.
        g.MapPost("/mes-officines/{officine:guid}/charte", async (Guid officine, [FromForm] string? version, [FromForm] string? lu, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            int? v = int.TryParse(version, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
            var statut = await depot.SignerCharteAsync(ctx.EmpreinteJeton()!, officine, v, lu == "oui", codes.EmpreinteAction(ActionsCode.Charte, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"/mes-officines/{officine}/reseaux?ok=charte_signee"
                // Script 057 : une charte non lue repart de la première partie ; tout autre refus revient à la dernière (le formulaire s'y trouve ;
                // la base borne « partie » : 99 = la dernière), champs gardés par ecrans.js
                : $"/mes-officines/{officine}/charte?partie={(statut == "charte_non_lue" ? 1 : 99)}&erreur={CleReseau(statut)}");
        }).RequireRateLimiting("code");

        foreach (var (route, adherer) in new[] { ("adhesion", true), ("depart", false) })
        {
            g.MapPost($"/mes-officines/{{officine:guid}}/{route}", async (Guid officine, [FromForm] string? niveau, [FromForm] string? code, HttpContext ctx,
                DepotEcrans depot, CodesSecondFacteur codes) =>
            {
                var n = niveau is "national" or "region" or "wilaya" or "daira" or "commune" ? niveau : null;
                var statut = n is null ? "niveau"
                    : await depot.ReseauDefautAsync(ctx.EmpreinteJeton()!, officine, adherer, n, codes.EmpreinteAction(ActionsCode.Reseau, code), ctx.RequestAborted);
                return Results.Redirect(statut == "ok"
                    ? $"/mes-officines/{officine}/reseaux?ok={(adherer ? "reseau_rejoint" : "reseau_quitte")}"
                    : $"/mes-officines/{officine}/reseaux?erreur={CleReseau(statut)}");
            }).RequireRateLimiting("code");
        }

        // Script central 049 (réseau RS3b) : réseaux d'entraide. Droit « ordres », code de confirmation ; contrôles par la base avant le
        // code ; jamais un texte saisi renvoyé dans l'adresse. Le code d'invitation est tiré ici, montré une seule fois (CodesAffiches),
        // seule son empreinte part vers la base.
        g.MapPost("/mes-officines/{officine:guid}/entraide-creer", async (Guid officine, [FromForm] string? intitule, [FromForm] string? visibilite,
            [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var (statut, _) = await depot.EntraideCreerAsync(ctx.EmpreinteJeton()!, officine, intitule?.Trim(), visibilite, codes.EmpreinteAction(ActionsCode.Entraide, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"/mes-officines/{officine}/entraide?ok=entraide_cree"
                : $"/mes-officines/{officine}/entraide?onglet=nouveau&erreur={CleEntraide(statut)}");
        }).RequireRateLimiting("code");

        foreach (var fonction in new[] { "demander", "quitter", "inviter" })
        {
            g.MapPost($"/mes-officines/{{officine:guid}}/entraide-{fonction}", async (Guid officine, [FromForm] string? reseau, [FromForm] string? code,
                HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, CodesAffiches affiches) =>
            {
                var retour = fonction == "demander" ? $"/mes-officines/{officine}/entraide-liste" : $"/mes-officines/{officine}/entraide";
                if (!Guid.TryParseExact(reseau, "D", out var r)) return Results.Redirect($"{retour}?erreur=entraide_reseau");
                var invitation = fonction == "inviter" ? InvitationsEntraide.Generer() : null;
                var statut = await depot.EntraideReseauAsync(fonction, ctx.EmpreinteJeton()!, officine, r,
                    invitation is null ? null : InvitationsEntraide.Empreinte(invitation), codes.EmpreinteAction(ActionsCode.Entraide, code), ctx.RequestAborted);
                if (statut is not ("ok" or "ok_dissous")) return Results.Redirect($"{retour}?erreur={CleEntraide(statut)}");
                if (invitation is not null)
                {
                    var reference = affiches.Garder(ctx.Session()!.Id, officine, CodesAffiches.Invitation, invitation);
                    return Results.Redirect($"{retour}?ok=entraide_invitation_creee&ref={reference}");
                }
                // Départ : un réseau resté à un seul membre est dissous (E6), la base le dit (« ok_dissous »)
                return Results.Redirect($"{retour}?ok={(fonction == "demander" ? "entraide_demandee" : statut == "ok_dissous" ? "entraide_dissous" : "entraide_quitte")}");
            }).RequireRateLimiting("code");
        }

        g.MapPost("/mes-officines/{officine:guid}/entraide-rejoindre", async (Guid officine, [FromForm] string? invitation, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var statut = await depot.EntraideRejoindreAsync(ctx.EmpreinteJeton()!, officine, InvitationsEntraide.Empreinte(invitation),
                codes.EmpreinteAction(ActionsCode.Entraide, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"/mes-officines/{officine}/entraide?onglet=demandes&ok=entraide_demandee"
                : $"/mes-officines/{officine}/entraide?onglet=nouveau&erreur={CleEntraide(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/mes-officines/{officine:guid}/entraide-repondre", async (Guid officine, [FromForm] string? demande, [FromForm] string? reponse,
            [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var page = $"/mes-officines/{officine}/entraide?onglet=demandes";
            if (!long.TryParse(demande, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var d)
                || reponse is not ("accepter" or "refuser"))
                return Results.Redirect($"{page}&erreur=entraide_demande");
            var (statut, etat) = await depot.EntraideRepondreAsync(ctx.EmpreinteJeton()!, officine, d, reponse == "accepter", codes.EmpreinteAction(ActionsCode.Entraide, code),
                ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"{page}&ok={etat switch { "acceptee" => "entraide_acceptee", "refusee" => "entraide_refusee", _ => "entraide_repondu" }}"
                : $"{page}&erreur={CleEntraide(statut)}");
        }).RequireRateLimiting("code");

        // Script central 051 (RS3d) : proposition de mise à jour des référentiels de l'officine (droit « ordres », code de confirmation ;
        // contrôles par la base avant le code ; ordre(s) « referentiel » confirmés par le titulaire sur le poste)
        g.MapPost("/mes-officines/{officine:guid}/referentiel", async (Guid officine, [FromForm] string? code, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes) =>
        {
            var (statut, _) = await depot.ProposerReferentielAsync(ctx.EmpreinteJeton()!, officine, codes.EmpreinteAction(ActionsCode.Referentiel, code), ctx.RequestAborted);
            var cle = Messages.Erreurs.ContainsKey("referentiel_" + statut) ? "referentiel_" + statut
                : Messages.EstStatutCode(statut) ? statut : "referentiel_refuse";
            return Results.Redirect(statut == "ok"
                ? $"/mes-officines/{officine}/referentiels?ok=referentiel_propose"
                : $"/mes-officines/{officine}/referentiels?erreur={cle}");
        }).RequireRateLimiting("code");

        // Script central 053 (RS3c) : votes (proposer, voter, répondre si visé), plaintes, dossiers de l'éditeur. Droit « ordres » (titulaire),
        // code de confirmation ; contrôles par la base avant le code ; jamais un texte saisi renvoyé dans l'adresse.
        g.MapPost("/mes-officines/{officine:guid}/vote-proposer", async (Guid officine, [FromForm] string? reseau, [FromForm] string? objet,
            [FromForm] string? vise, [FromForm] string? valeur, [FromForm] string? categorie, [FromForm] string? texte, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var page = $"/mes-officines/{officine}/entraide-votes?onglet=proposer";
            if (!Guid.TryParseExact(reseau, "D", out var r)) return Results.Redirect($"{page}&erreur=vote_reseau");
            Guid? v = Guid.TryParseExact(vise, "D", out var g2) ? g2 : null;
            var statut = await depot.ReseauProposerVoteAsync(ctx.EmpreinteJeton()!, officine, r, objet, v, valeur?.Trim(), categorie, TexteSaisi.UnParagraphe(texte),
                codes.EmpreinteAction(ActionsCode.Vote, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"/mes-officines/{officine}/entraide-votes?ok=vote_propose" : $"{page}&erreur={CleVote(statut)}");
        }).RequireRateLimiting("code");

        foreach (var (route, reponse) in new[] { ("vote-voter", false), ("vote-repondre", true) })
        {
            g.MapPost($"/mes-officines/{{officine:guid}}/{route}", async (Guid officine, [FromForm] string? vote, [FromForm] string? valeur, [FromForm] string? code,
                HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
            {
                var page = $"/mes-officines/{officine}/entraide-votes";
                if (!long.TryParse(vote, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var v))
                    return Results.Redirect($"{page}?erreur=vote_vote");
                var statut = await depot.ReseauVoteAsync(reponse, ctx.EmpreinteJeton()!, officine, v, TexteSaisi.UnParagraphe(valeur), codes.EmpreinteAction(ActionsCode.Vote, code), ctx.RequestAborted);
                return Results.Redirect(statut == "ok" ? $"{page}?ok={(reponse ? "vote_reponse" : "vote_depose")}" : $"{page}?erreur={CleVote(statut)}");
            }).RequireRateLimiting("code");
        }

        g.MapPost("/mes-officines/{officine:guid}/plainte-porter", async (Guid officine, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var formulaire = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var page = $"/mes-officines/{officine}/entraide-votes?onglet=plaintes";
            if (!Guid.TryParseExact(formulaire["reseau"].ToString(), "D", out var r)) return Results.Redirect($"{page}&erreur=plainte_reseau");
            if (!Guid.TryParseExact(formulaire["vise"].ToString(), "D", out var v)) return Results.Redirect($"{page}&erreur=plainte_vise");
            // Script central 077 : « sans_reciprocite » n'est plus un fait reprochable (refusé comme un fait inconnu)
            var faits = formulaire["faits"].Where(f => f is "limites" or "essais_quantites").Select(f => f!).Distinct().ToList();
            if (formulaire["faits"].Count != faits.Count) return Results.Redirect($"{page}&erreur=plainte_faits");
            var (statut, resultat) = await depot.ReseauPorterPlainteAsync(ctx.EmpreinteJeton()!, officine, r, v, faits, TexteSaisi.UnParagraphe(formulaire["texte"].ToString()),
                codes.EmpreinteAction(ActionsCode.Plainte, formulaire["code"].ToString()), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{page}&ok=plainte_{resultat}" : $"{page}&erreur={ClePlainte(statut)}");
        }).RequireRateLimiting("code");

        // Script central 060 : demande d'expulsion pour faute grave (droit « Réseaux d'officines », code de confirmation ; soumise à l'éditeur)
        g.MapPost("/mes-officines/{officine:guid}/faute-grave", async (Guid officine, [FromForm] string? reseau, [FromForm] string? vise, [FromForm] string? motif,
            [FromForm] string? faits, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var page = $"/mes-officines/{officine}/entraide-votes?onglet=fautes";
            if (!Guid.TryParseExact(reseau, "D", out var r)) return Results.Redirect($"{page}&erreur=faute_reseau");
            Guid? v = Guid.TryParseExact(vise, "D", out var g2) ? g2 : null;
            var statut = await depot.ReseauFauteGraveAsync(ctx.EmpreinteJeton()!, officine, r, v, motif, TexteSaisi.UnParagraphe(faits), codes.EmpreinteAction(ActionsCode.FauteGrave, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{page}&ok=faute_ok" : $"{page}&erreur={CleFaute(statut)}");
        }).RequireRateLimiting("code");

        // Éditeur : décision sur une demande pour faute grave (prouvée : le vote d'expulsion s'ouvre ; non prouvée : demande refusée)
        g.MapPost("/fautes-reseau/{faute:long}/decision", async (long faute, [FromForm] string? decision, [FromForm] string? texte, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.EditeurDeciderFauteAsync(ctx.EmpreinteJeton()!, faute, decision, TexteSaisi.UnParagraphe(texte), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var cle = Messages.Erreurs.ContainsKey("fautediteur_" + statut) ? "fautediteur_" + statut : Messages.EstStatutCode(statut) ? statut : "fautediteur_faute";
            return Results.Redirect(statut == "ok" ? "/fautes-reseau?ok=fautediteur_ok" : $"/fautes-reseau?erreur={cle}");
        }).RequireRateLimiting("code");

        // Éditeur : décision sur un dossier de récidive d'un réseau par défaut (a + c)
        g.MapPost("/dossiers-reseau/{dossier:long}/decision", async (long dossier, [FromForm] string? decision, [FromForm] string? texte, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            // Revue I2 : comme les autres actions de l'éditeur, le rôle est revérifié ici (en plus du contrôle d'accès et de la base)
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.EditeurDeciderDossierAsync(ctx.EmpreinteJeton()!, dossier, decision, TexteSaisi.UnParagraphe(texte), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var cle = Messages.Erreurs.ContainsKey("dossierreseau_" + statut) ? "dossierreseau_" + statut : Messages.EstStatutCode(statut) ? statut : "dossierreseau_dossier";
            return Results.Redirect(statut == "ok" ? "/dossiers-reseau?ok=dossierreseau_decide" : $"/dossiers-reseau?erreur={cle}");
        }).RequireRateLimiting("code");

        // Code de confirmation d'une action (second facteur à chaque action sensible)
        g.MapPost("/code-action", async ([FromForm] string? retour, [FromForm] string? action, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes,
            ChoixEnvoiCodes envoi, ILoggerFactory journaux) =>
        {
            // Action du code : liste fermée (ActionsCode), la connexion a sa propre route ; une valeur inconnue est refusée, rien ne part
            if (ActionsCode.Trouver(action) is not { } demandee || demandee.Cle == ActionsCode.Connexion)
                return Results.Redirect(AvecParametre(RetourLocal(retour, "/officines"), "erreur=action_inconnue"));
            var (erreur, indication) = await EnvoyerCodeIndiqueAsync(depot, codes, envoi, ctx.EmpreinteJeton()!, demandee.Cle, RetourLocal(retour, "/officines"), journaux,
                ctx.RequestAborted);
            ctx.Items[CleIndication] = indication;
            return Results.Redirect(AvecParametre(RetourLocal(retour, "/officines"), erreur is null ? "ok=code_envoye" : $"erreur={erreur}"));
        }).RequireRateLimiting("code");

        g.MapPost("/creer-officine", async ([FromForm] string? code, [FromForm] string? motif, [FromForm] string? libelle, [FromForm] string? confirmation,
            [FromForm] string? serveur, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, EpinglageAutorite autorite, CodesAffiches affiches) =>
        {
            // Revue n° 108 : comme les autres actions de l'éditeur, le rôle est revérifié ici (en plus du contrôle d'accès et de la base)
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            if (autorite.Empreinte() is not { } epinglage) return Results.Redirect("/officines/nouvelle?erreur=autorite");
            var (activation, empreinte) = CodeActivation(epinglage);
            var srv = serveur ?? "principal";
            var (statut, officine) = await depot.CreerOfficineAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Editeur, code), TexteSaisi.UnParagraphe(motif), libelle, confirmation, srv,
                empreinte, ctx.RequestAborted);
            if (statut != "ok" || officine is null) return Results.Redirect($"/officines/nouvelle?erreur={Cle(statut)}");
            var reference = affiches.Garder(ctx.Session()!.Id, officine.Value, srv, activation);
            return Results.Redirect($"/officines/{officine}/code-affiche?ref={reference}");
        }).RequireRateLimiting("code");

        g.MapPost("/officines/{officine:guid}/nouveau-code", async (Guid officine, [FromForm] string? code, [FromForm] string? motif,
            [FromForm] string? confirmation, [FromForm] string? serveur, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes,
            EpinglageAutorite autorite, CodesAffiches affiches) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");   // revue n° 108
            var page = $"/officines/{officine}/nouveau-code";
            if (autorite.Empreinte() is not { } epinglage) return Results.Redirect($"{page}?erreur=autorite");
            var (activation, empreinte) = CodeActivation(epinglage);
            var srv = serveur ?? "principal";
            var statut = await depot.NouveauCodeActivationAsync(ctx.EmpreinteJeton()!, officine, codes.EmpreinteAction(ActionsCode.Editeur, code), TexteSaisi.UnParagraphe(motif), confirmation, srv,
                empreinte, ctx.RequestAborted);
            if (statut != "ok") return Results.Redirect($"{page}?serveur={srv}&erreur={Cle(statut)}");
            var reference = affiches.Garder(ctx.Session()!.Id, officine, srv, activation);
            return Results.Redirect($"/officines/{officine}/code-affiche?ref={reference}");
        }).RequireRateLimiting("code");

        g.MapPost("/officines/{officine:guid}/revoquer-certificat", async (Guid officine, [FromForm] string? code, [FromForm] string? motif,
            [FromForm] string? empreinte, [FromForm] string? confirmation, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");   // revue n° 108
            var statut = await depot.RevoquerCertificatAsync(ctx.EmpreinteJeton()!, officine, codes.EmpreinteAction(ActionsCode.Editeur, code), TexteSaisi.UnParagraphe(motif), empreinte, confirmation,
                ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"/officines/{officine}?rubrique=certificats&ok=certificat_revoque"
                : $"/officines/{officine}/revoquer-certificat?empreinte={Uri.EscapeDataString(empreinte ?? "")}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/officines/{officine:guid}/revoquer-serveur", async (Guid officine, [FromForm] string? code, [FromForm] string? motif,
            [FromForm] string? serveur, [FromForm] string? confirmation, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");   // revue n° 108
            var srv = serveur is "second" ? "second" : "principal";
            var statut = await depot.RevoquerServeurAsync(ctx.EmpreinteJeton()!, officine, codes.EmpreinteAction(ActionsCode.Editeur, code), TexteSaisi.UnParagraphe(motif), srv, confirmation,
                ctx.RequestAborted);
            return Results.Redirect(statut == "ok"
                ? $"/officines/{officine}?rubrique=certificats&ok=serveur_revoque"
                : $"/officines/{officine}/revoquer-serveur?serveur={srv}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        // Lot S7.6 : envoi des codes (réglage, e-mail d'essai) et contact des comptes, éditeur seulement
        ActionsEnvoiCodes.Mapper(g);
        // Script central 052 : noms refusés des réseaux d'entraide, référence des référentiels (éditeur)
        ActionsReseauEditeur.Mapper(g);
        // Scripts centraux 080 et 083 : Tracodex Qarib (vitrine publique), écrans de l'éditeur
        ActionsVitrine.Mapper(g);
        // Scripts centraux 091 et 092 (lot C7) : Tracodex Qarib « ordonnance et réservation », écrans de l'éditeur
        ActionsPatients.Mapper(g);
        // Script central 102 : service matériel, lot 1 (fournisseurs, catalogue, formules), écrans de l'éditeur
        ActionsMateriel.Mapper(g);
        ActionsMaterielCommandes.Mapper(g);
        ActionsMaterielParc.Mapper(g);
        // Script central 106 : interventions (éditeur) et rapport du technicien
        ActionsMaterielInterventions.Mapper(g);
        // Script central 132 : engagement de confidentialité du technicien (aperçu du texte exact, acceptation liée à son empreinte)
        ActionsEngagementTechnicien.Mapper(g);
        ActionsMaterielDemandes.Mapper(g);
        // Scripts centraux 063 et 064 : pharmacies de garde (responsable de zone ou éditeur ; confirmation par le titulaire de l'officine)
        ActionsGardes.Mapper(g);
        // Scripts centraux 110 et 111 : version légère (officines sans le logiciel complet), écrans de l'éditeur
        ActionsLegere.Mapper(g);
        // Sous-lot 1f (script central 113) : liens et premières demandes d'adhésion ; image de la photo de l'agrément (GET, même session)
        ActionsDemandes.Mapper(g);
        ActionsDemandes.MapperImage(app);
        // Script central 115 : passage en douceur vers le logiciel complet (titulaire léger : demande de démonstration ; éditeur : suivi, texte d'offre)
        ActionsPassage.Mapper(g);
        // Script central 121 (H2-1) : mises en relation d'une officine légère (accepter avec code, refuser, retirer avec code)
        ActionsRelations.Mapper(g);
        // Script central 122 (H2-2) : réponse du titulaire léger aux demandes de produits (sans code) ; compteur des demandes à traiter (GET, hors
        // du contrôle d'accès : ne prolonge pas la session)
        ActionsDemandesRecues.Mapper(g);
        ActionsDemandesRecues.MapperCompteur(app);
        // Script central 124 (H2-4) : règlements avec les confrères reliés (déclarer avec code ; confirmer avec code, contester, annuler)
        ActionsReglementsLegere.Mapper(g);
        ActionsReferentielProduits.Mapper(g);
        ActionsInvitationsLegere.Mapper(g);
        ActionsDemandesEnvoyeesLegere.Mapper(g);
        // Script central 038 : remise à zéro du mot de passe d'un autre compte, éditeur seulement
        ActionsEnvoiCodes.MapperRemise(g);
    }

    /// <summary>Code d'activation (format du poste : secret + début de l'empreinte de l'autorité) et empreinte du secret (seule gardée en base).</summary>
    public static (string Code, string Empreinte) CodeActivation(string empreinteAutorite)
    {
        var code = CodeActivationSync.Generer(empreinteAutorite);
        return (code, CodeActivationSync.EmpreinteSecret(CodeActivationSync.Lire(code)!.Value.Secret));
    }

    /// <summary>Clé de ctx.Items : indication masquée du canal du code qui vient d'être envoyé (posée par « code-action », lue par le filtre).</summary>
    public const string CleIndication = "ecrans-indication-code";

    /// <summary>
    /// Saisie gardée (revue I7) : pour un formulaire qui se désigne (champ caché « formulaire »), un refus (« erreur= ») ou « Envoyer un
    /// code » (« ok=code_envoye ») garde sa saisie en mémoire du serveur (session, page de retour, 10 minutes) et ajoute sa référence
    /// « s » à l'adresse de retour ; une réussite l'oublie. Jamais de texte dans l'adresse, jamais de mot de passe ni de code
    /// (<see cref="SaisiesGardees.Gardable"/>).
    /// </summary>
    public static async ValueTask<object?> GarderSaisieAsync(EndpointFilterInvocationContext contexte, EndpointFilterDelegate suite)
    {
        var resultat = await suite(contexte);
        var ctx = contexte.HttpContext;
        if (resultat is not Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult { Url: { } url } || ctx.Session() is not { } session
            || !ctx.Request.HasFormContentType) return resultat;
        var formulaire = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        var id = formulaire[SaisiesGardees.ChampFormulaire].ToString();
        if (!SaisiesGardees.FormulaireValide(id)) return resultat;
        var saisies = ctx.RequestServices.GetRequiredService<SaisiesGardees>();
        var morceaux = url.Split('?', 2);
        var requete = morceaux.Length > 1 ? Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(morceaux[1]) : [];
        var ok = requete.TryGetValue("ok", out var o) ? o.ToString() : null;
        if (requete.ContainsKey("erreur") || ok is "code_envoye" or "engagement_apercu")
        {
            var reference = saisies.Garder(session.Id, morceaux[0], id, formulaire, ctx.Items[CleIndication] as string);
            return reference is null ? resultat : Results.Redirect(AvecSaisie(url, reference));
        }
        if (ok is not null) saisies.Oublier(session.Id, id);
        return resultat;
    }

    /// <summary>Adresse avec la référence de la saisie gardée (« s ») ; une ancienne référence est remplacée.</summary>
    public static string AvecSaisie(string adresse, string reference)
    {
        var morceaux = adresse.Split('?', 2);
        var autres = morceaux.Length > 1
            ? morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(p => !p.StartsWith(SaisiesGardees.Parametre + "=", StringComparison.Ordinal))
            : [];
        return $"{morceaux[0]}?{string.Join('&', autres.Append($"{SaisiesGardees.Parametre}={reference}"))}";
    }

    /// <summary>Adresse de retour locale seulement (jamais une autre origine).</summary>
    public static string RetourLocal(string? retour, string defaut) =>
        retour is { Length: > 1 and < 300 } r && r[0] == '/' && r[1] != '/' && r[1] != '\\' && !r.Contains("://", StringComparison.Ordinal) && !r.Contains('\\')
            ? r : defaut;

    private static string AvecParametre(string adresse, string parametre)
    {
        var sansMessage = string.Join('&', adresse.Split('?', 2) is [_, var q] ? q.Split('&').Where(p => !p.StartsWith("ok=") && !p.StartsWith("erreur=")) : []);
        var chemin = adresse.Split('?', 2)[0];
        return sansMessage.Length > 0 ? $"{chemin}?{sansMessage}&{parametre}" : $"{chemin}?{parametre}";
    }

    private static string Cle(string? statut) => statut is not null && Messages.Erreurs.ContainsKey(statut) ? statut : "officine";

    /// <summary>Script central 053 : statut d'un vote ou d'une plainte → clé du message (code de confirmation compris).</summary>
    private static string CleVote(string? statut) =>
        Messages.Erreurs.ContainsKey("vote_" + statut) ? "vote_" + statut : Messages.EstStatutCode(statut) ? statut : "vote_refuse";

    /// <summary>Script central 060 : statut d'une demande pour faute grave (membre) → clé du message (code de confirmation compris).</summary>
    private static string CleFaute(string? statut) =>
        Messages.Erreurs.ContainsKey("faute_" + statut) ? "faute_" + statut : Messages.EstStatutCode(statut) ? statut : "faute_refuse";

    private static string ClePlainte(string? statut) =>
        Messages.Erreurs.ContainsKey("plainte_" + statut) ? "plainte_" + statut : Messages.EstStatutCode(statut) ? statut : "plainte_refuse";

    /// <summary>Script central 049 : statut d'une décision sur les réseaux d'entraide → clé du message (code de confirmation compris).</summary>
    private static string CleEntraide(string? statut) =>
        Messages.Erreurs.ContainsKey("entraide_" + statut) ? "entraide_" + statut : Messages.EstStatutCode(statut) ? statut : "entraide_refuse";

    /// <summary>Script central 047 : statut d'une décision sur les réseaux → clé du message (code de confirmation compris).</summary>
    private static string CleReseau(string? statut) =>
        Messages.Erreurs.ContainsKey("reseau_" + statut) ? "reseau_" + statut : Messages.EstStatutCode(statut) ? statut : "reseau_refuse";

    /// <summary>
    /// Tire un code, garde son empreinte HMAC en base, l'envoie sur le canal du réglage (lot S7.6) ; rend null ou la clé du message
    /// d'erreur. Résultat de chaque canal noté au journal des accès (jamais le code, l'adresse ni le numéro).
    /// </summary>
    private static async Task<string?> EnvoyerCodeAsync(DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes choix, string empreinteJeton, string action,
        string? retour, ILoggerFactory journaux, CancellationToken ct) =>
        (await EnvoyerCodeIndiqueAsync(depot, codes, choix, empreinteJeton, action, retour, journaux, ct)).Erreur;

    /// <summary>
    /// Comme <see cref="EnvoyerCodeAsync"/>, avec en plus l'indication MASQUÉE du canal réellement parti (« Code envoyé par e-mail à
    /// a•••@•••.dz, valable 5 minutes, usage unique. ») ; jamais l'adresse ni le numéro en entier.
    /// </summary>
    private static async Task<(string? Erreur, string? Indication)> EnvoyerCodeIndiqueAsync(DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes choix,
        string empreinteJeton, string action, string? retour, ILoggerFactory journaux, CancellationToken ct)
    {
        var contexte = ActionsCode.Trouver(action) ?? throw new ArgumentException("Action de code inconnue.", nameof(action));
        var journal = journaux.CreateLogger("Pharma.Cloud.Web.Codes");
        var (envoi, refus) = await choix.ChoisirAsync(empreinteJeton, ct);
        if (envoi is null)
        {
            await depot.NoterEnvoiAsync(empreinteJeton, "code_envoi", "reglage:incomplet", ct);
            return (refus ?? ChoixEnvoiCodes.RefusIncomplet, null);
        }
        var code = CodesSecondFacteur.Tirer();
        var (statut, destinataire) = await depot.CreerCodeAsync(empreinteJeton, ActionsCode.ObjetBase(action), codes.Empreinte(ActionsCode.ObjetEmpreinte(action), code)!, envoi.Canal,
            action == ActionsCode.Connexion ? null : action, ct);
        if (statut is "trop_de_codes" or "sans_contact" or "session") return (CleRefusCode(statut, envoi.Canal), null);
        if (statut != "envoye" || destinataire is null) return ("envoi", null);
        // Code créé : l'envoi et sa trace ne dépendent plus de la requête du navigateur (délai propre de 30 s au plus)
        using var delai = new CancellationTokenSource(EnvoisCodes.DelaiMaximum);
        var nomOfficine = action == ActionsCode.Connexion ? null : await NomOfficineAsync(depot, empreinteJeton, retour, journal, ct);
        var resultats = await EnvoisCodes.EnvoyerAsync(envoi, destinataire with { Contexte = new ContexteCode(contexte, nomOfficine) }, code, delai.Token);
        foreach (var r in resultats)
        {
            await depot.NoterEnvoiAsync(empreinteJeton, "code_envoi", r.Objet, CancellationToken.None);
            if (!r.Parti) journal.LogWarning("Envoi d'un code de second facteur : {Canal} {Resultat} ({Type})", r.Canal, r.Resultat, r.TypeErreur ?? "-");
        }
        if (resultats.Any(r => r.Parti))
            return (null, MasqueContact.Indication(resultats.Any(r => r is { Parti: true, Canal: "email" }), destinataire.Email,
                resultats.Any(r => r is { Parti: true, Canal: "sms" }), destinataire.Telephone));
        return (resultats.All(r => r.Canal == "sms" && r.Resultat == "indisponible") ? "sms_indisponible"
            : resultats.All(r => r.Resultat == "sans_contact") ? CleRefusCode("sans_contact", envoi.Canal) : "envoi", null);
    }

    /// <summary>
    /// Nom de l'officine concernée par le code, LU EN BASE (liste des officines du compte, rattachement vérifié par la base) à partir de
    /// l'identifiant d'officine de l'adresse de retour (« /mes-officines/&lt;id&gt;/… ») ; null si absent ou inconnu (jamais déduit de l'adresse e-mail).
    /// </summary>
    internal static async Task<string?> NomOfficineAsync(DepotEcrans depot, string empreinteJeton, string? retour, ILogger journal, CancellationToken ct)
    {
        var m = retour is null ? null : OfficineDeRetour.Match(retour);
        if (m is not { Success: true } || !Guid.TryParseExact(m.Groups[1].Value, "D", out var id)) return null;
        try
        {
            var t = await depot.TitulaireOfficinesAsync(empreinteJeton, ct);
            return t.Lignes.Where(l => t.Valeur(l, "id") is Guid g && g == id).Select(l => t.Valeur(l, "libelle") as string).FirstOrDefault();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            journal.LogWarning("Nom de l'officine du code non lu ({Type})", e.GetType().Name);
            return null;
        }
    }

    private static readonly System.Text.RegularExpressions.Regex OfficineDeRetour =
        new(@"^/(?:mes-)?officines/([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})(?:[/?]|$)",
            System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    /// <summary>
    /// Clé du message d'un refus de code (règle pure, testée ; 2026-11-22) : compte sans contact alors que le code part par e-mail
    /// (canal « E-mail », ou « E-mail et SMS » ramené à l'e-mail sans fournisseur SMS) → « sans_email » (votre compte n'a pas d'adresse
    /// e-mail…) au lieu du message général ; autres statuts inchangés.
    /// </summary>
    public static string CleRefusCode(string statut, string canal) => statut == "sans_contact" && canal == "email" ? "sans_email" : statut;
}
