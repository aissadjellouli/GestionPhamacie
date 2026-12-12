using System.Text;

namespace Pharma.Cloud.Web.Codes;

/// <summary>Une action pour laquelle un code de confirmation peut être demandé (liste fermée, <see cref="ActionsCode"/>).</summary>
/// <param name="Cle">Valeur du champ caché « action » du formulaire (minuscules, chiffres, tiret bas).</param>
/// <param name="Objet">Objet de l'e-mail du code.</param>
/// <param name="Libelle">Action rappelée dans le texte de l'e-mail et dans le fichier de développement.</param>
public sealed record ActionCode(string Cle, string Objet, string Libelle);

/// <summary>
/// Liste fermée des actions qui demandent un code (2026-11-29). Chaque demande de code porte une action ; le code est RÉSERVÉ à cette
/// action : son empreinte HMAC est calculée avec l'objet « action:&lt;clé&gt; » (la base garde l'objet « action », script central
/// inchangé), à la création comme à la vérification. Un code demandé pour une action est donc refusé (« faux ») sur une autre.
/// La connexion garde l'objet « connexion » de l'empreinte et de la base.
/// </summary>
public static class ActionsCode
{
    public const string Connexion = "connexion";
    public const string Charte = "charte";
    public const string Reseau = "reseau";
    public const string Entraide = "entraide";
    public const string Vote = "vote";
    public const string Plainte = "plainte";
    public const string FauteGrave = "faute_grave";
    public const string Retrait = "retrait";
    public const string Ordre = "ordre";
    public const string Referentiel = "referentiel";
    public const string Reglages = "reglages";
    public const string Editeur = "editeur";
    public const string Garde = "garde";
    /// <summary>Version légère (scripts centraux 110 et 111) : création, fiche, état et interrupteurs d'une officine légère.</summary>
    public const string Legere = "legere";
    /// <summary>Version légère, sous-lot 1f (script central 113) : liens et premières demandes d'adhésion (lien, pièce, décision, effacement).</summary>
    public const string Demande = "demande";
    /// <summary>Version légère (script central 115) : demande de démonstration du logiciel complet par le titulaire d'une officine légère.</summary>
    public const string Passage = "passage";
    /// <summary>H2-1 (script central 121) : le titulaire d'une officine légère accepte ou retire une mise en relation avec une officine équipée.</summary>
    public const string Relation = "relation";
    /// <summary>H2-3 (script central 123) : le titulaire d'une officine légère remet les boîtes d'une demande (lots, prix) ; H2-4 : règlements.</summary>
    public const string Echange = "echange";

    public static readonly IReadOnlyList<ActionCode> Toutes =
    [
        new(Connexion, "Code de connexion", "connexion aux écrans du central"),
        new(Charte, "Code pour signer la charte des réseaux", "signature de la charte des réseaux"),
        new(Reseau, "Code pour rejoindre ou quitter un réseau", "adhésion à un réseau ou départ d'un réseau"),
        new(Entraide, "Code pour une action d'entraide", "réseau d'entraide (création, demande, invitation, réponse ou départ)"),
        new(Vote, "Code pour voter", "vote d'un réseau (proposition, vote ou réponse)"),
        new(Plainte, "Code pour déposer une plainte", "dépôt d'une plainte"),
        new(FauteGrave, "Code pour une demande pour faute grave", "demande pour faute grave"),
        new(Retrait, "Code pour retirer une officine de votre compte", "retrait d'une officine de votre compte"),
        new(Ordre, "Code pour confirmer un ordre envoyé à l'officine", "ordre ou message envoyé à l'officine"),
        new(Referentiel, "Code pour confirmer l'envoi des référentiels à l'officine", "envoi des référentiels à l'officine"),
        new(Reglages, "Code pour confirmer des réglages communs", "envoi de réglages communs aux officines"),
        new(Editeur, "Code pour une action de l'éditeur", "action de l'éditeur"),
        new(Garde, "Code pour une action sur les pharmacies de garde", "pharmacies de garde (inscription, retrait, confirmation ou décision sur une liste)"),
        new(Legere, "Code pour une action de la version légère", "version légère (création d'une officine, fiche, état ou services)"),
        new(Demande, "Code pour une première demande d'adhésion", "première demande d'adhésion (lien, photo de l'agrément, décision ou effacement)"),
        new(Passage, "Code pour demander une démonstration", "demande de démonstration du logiciel complet"),
        new(Relation, "Code pour une mise en relation avec un confrère", "mise en relation avec une officine équipée (acceptation ou retrait)"),
        new(Echange, "Code pour une remise ou un règlement avec un confrère", "remise de produits ou règlement avec un confrère (valeur au registre)"),
    ];

    /// <summary>L'action de la liste fermée, ou null si la valeur est inconnue (jamais une valeur libre).</summary>
    public static ActionCode? Trouver(string? cle) => cle is null ? null : Toutes.FirstOrDefault(a => string.Equals(a.Cle, cle, StringComparison.Ordinal));

    /// <summary>Objet noté en base (script central 037 : « connexion » ou « action »), inchangé.</summary>
    public static string ObjetBase(string cle) => cle == Connexion ? "connexion" : "action";

    /// <summary>Objet de l'empreinte HMAC : « connexion » inchangé, sinon « action:&lt;clé&gt; » (code réservé à l'action).</summary>
    public static string ObjetEmpreinte(string cle) => cle == Connexion ? "connexion" : "action:" + cle;
}

/// <summary>Contexte d'un code envoyé : l'action et, si la base le dit, le nom de l'officine concernée (jamais déduit de l'adresse).</summary>
public sealed record ContexteCode(ActionCode Action, string? NomOfficine)
{
    public static readonly ContexteCode Connexion = new(ActionsCode.Trouver(ActionsCode.Connexion)!, null);
}

/// <summary>Texte de l'e-mail du code selon l'action (la première ligne « Envoyé par : … » est ajoutée par l'envoi).</summary>
public static class TexteCode
{
    public static string Objet(ContexteCode contexte) => contexte.Action.Objet;

    public static string Corps(ContexteCode contexte, string code)
    {
        var texte = new StringBuilder();
        texte.AppendLine("Bonjour,").AppendLine();
        texte.AppendLine($"Action concernée : {contexte.Action.Libelle}.");
        if (NomPropre(contexte.NomOfficine) is { } nom) texte.AppendLine($"Officine concernée : {nom}.");
        texte.AppendLine().AppendLine($"Votre code : {code}");
        texte.AppendLine("Il est valable 5 minutes, ne sert qu'une fois et n'est valable que pour cette action.").AppendLine();
        texte.Append("Si vous n'êtes pas à l'origine de cette demande, ne communiquez ce code à personne et prévenez l'éditeur.");
        return texte.ToString();
    }

    /// <summary>Nom lu en base, sans retour à la ligne ni caractère de contrôle ; null s'il est inconnu ou vide.</summary>
    public static string? NomPropre(string? nom)
    {
        if (nom is null) return null;
        var propre = new string(nom.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        return propre.Length == 0 ? null : propre.Length > 120 ? propre[..120] : propre;
    }
}
