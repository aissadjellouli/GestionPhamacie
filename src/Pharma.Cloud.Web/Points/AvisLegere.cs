using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>Un courriel de changement prêt à partir : sujet (liste fermée du journal), objet et texte.</summary>
public sealed record AvisLegereTexte(string Sujet, string Objet, string Corps);

/// <summary>
/// Version légère, sous-lot 1c (script central 112, décision B6 du 2026-12-10) : courriel au titulaire après chaque changement réussi fait
/// par l'éditeur (fiche, état, service de son officine, service général pour toutes les officines légères). Nature du changement et motif
/// seulement : aucune donnée d'un tiers, aucun lien piégeable (l'adresse des écrans vient du réglage, jamais de la requête). Envoi par le
/// compte SMTP du réglage « Envoi des codes » (le même que pour l'identifiant des comptes créés) ; sort noté au journal des accès (parti,
/// échec, aucun réglage), jamais l'adresse ni le texte. Un échec n'annule pas le changement, déjà fait : l'écran le signale.
/// </summary>
public static class AvisLegere
{
    /// <summary>Délai d'un envoi, et délai total (interrupteur général : un courriel par officine) au-delà duquel le reste n'est pas tenté.</summary>
    public static readonly TimeSpan DelaiEnvoi = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DelaiTotal = TimeSpan.FromSeconds(40);

    /// <summary>Envoie le courriel aux titulaires concernés ; renvoie le sort : « ok », « echec » (au moins un envoi en échec ou non tenté),
    /// « sans_reglage » (réglage d'envoi absent ou incomplet), « aucun » (aucun destinataire).</summary>
    public static async Task<string> EnvoyerAsync(HttpContext ctx, DepotEcrans depot, ChoixEnvoiCodes choix, ReglagesEcrans reglages, Guid? officine,
        Func<string, string?, AvisLegereTexte> texte)
    {
        var jeton = ctx.EmpreinteJeton()!;
        // Le changement est fait : l'envoi et sa trace ne dépendent plus du navigateur
        var ct = CancellationToken.None;
        var destinataires = await depot.LegereDestinatairesAsync(jeton, officine, ct);
        if (destinataires.Count == 0) return "aucun";
        var sujet = texte("", reglages.AdressePublique).Sujet;
        if (await depot.ReglageEnvoiAsync(jeton, ct) is not { } reglage || choix.Smtp(reglage) is not { } smtp)
        {
            await depot.LegereNoterAvisAsync(jeton, officine, sujet, "sans_reglage", ct);
            return "sans_reglage";
        }
        var envoi = choix.Courriel(smtp);
        var journal = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Pharma.Cloud.Web.VersionLegere");
        using var total = new CancellationTokenSource(DelaiTotal);
        var echecs = 0;
        foreach (var (off, nom, email) in destinataires)
        {
            var resultat = "echec";
            if (!total.IsCancellationRequested)
            {
                try
                {
                    using var un = CancellationTokenSource.CreateLinkedTokenSource(total.Token);
                    un.CancelAfter(DelaiEnvoi);
                    var t = texte(nom, reglages.AdressePublique);
                    await envoi.EnvoyerAsync(email, t.Objet, t.Corps, NatureCourriel.Autre, un.Token);
                    resultat = "ok";
                }
                catch (Exception e) when (e is not OutOfMemoryException)
                {
                    journal.LogWarning("Version légère : courriel de changement non parti ({Type})", e.GetType().Name);
                }
            }
            if (resultat != "ok") echecs++;
            await depot.LegereNoterAvisAsync(jeton, officine is null ? null : off, sujet, resultat, ct);
        }
        return echecs == 0 ? "ok" : "echec";
    }

    private const string Fin = "\n\nCe courriel vous est envoyé parce que vous êtes titulaire d'une officine de la version légère. "
        + "Aucune réponse n'est lue à cette adresse : pour toute question, contactez l'éditeur.";

    private static string Lien(string? adresse) => adresse is { Length: > 0 } a
        ? $"\n\nConsultez votre officine dans les écrans du central : {a.TrimEnd('/')}/mes-officines" : "";

    public static AvisLegereTexte Fiche(string nom, string? adresse, string motif) => new("fiche",
        "Version légère : la fiche de votre officine a été modifiée",
        $"L'éditeur a modifié la fiche de votre officine « {nom} ».\nMotif : {motif}{Lien(adresse)}{Fin}");

    public static AvisLegereTexte Etat(string nom, string? adresse, string etat, string motif) => new("etat",
        $"Version légère : votre officine est maintenant {LegereLibelles.Libelle(LegereLibelles.Etats, etat).ToLowerInvariant()}",
        $"L'éditeur a changé l'état de votre officine « {nom} » : {LegereLibelles.Libelle(LegereLibelles.Etats, etat).ToLowerInvariant()}.\n"
        + (etat switch
        {
            "suspendue" => "Tous les services de la version légère sont coupés tant que l'officine est suspendue.\n",
            "resiliee" => "La résiliation est définitive : votre compte n'a plus accès à cette officine.\n",
            _ => "Les services ouverts par l'éditeur sont de nouveau utilisables.\n",
        })
        + $"Motif : {motif}{(etat == "resiliee" ? "" : Lien(adresse))}{Fin}");

    public static AvisLegereTexte Service(string nom, string? adresse, string service, bool ouvert, string motif) => new("service",
        $"Version légère : service « {LegereLibelles.LibelleService(service)} » {(ouvert ? "ouvert" : "fermé")}",
        $"L'éditeur a {(ouvert ? "ouvert" : "fermé")} le service « {LegereLibelles.LibelleService(service)} » pour votre officine « {nom} »."
        + (ouvert ? " Il est utilisable dès qu'il est aussi ouvert pour toutes les officines de la version légère." : "")
        + $"\nMotif : {motif}{Lien(adresse)}{Fin}");

    public static AvisLegereTexte General(string nom, string? adresse, string service, bool ouvert, string motif) => new("general",
        $"Version légère : service « {LegereLibelles.LibelleService(service)} » {(ouvert ? "ouvert" : "fermé")} pour toutes les officines",
        $"L'éditeur a {(ouvert ? "ouvert" : "fermé")} le service « {LegereLibelles.LibelleService(service)} » pour toutes les officines de la version légère"
        + (nom.Length > 0 ? $", dont la vôtre (« {nom} »)" : "") + "."
        + (ouvert ? " Il est utilisable pour votre officine si l'éditeur l'a aussi ouvert pour elle." : "")
        + $"\nMotif : {motif}{Lien(adresse)}{Fin}");
}
