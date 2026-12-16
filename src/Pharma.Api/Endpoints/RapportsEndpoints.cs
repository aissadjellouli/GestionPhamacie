using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Rapports;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>Rapports d'activité : ventes, produits, marge (droit rapports.marges), clôtures (écarts : caisse.voir_ecart).</summary>
internal static class RapportsEndpoints
{
    public static void MapRapports(this RouteGroupBuilder api)
    {
        var rapports = api.MapGroup("/rapports");

        // ?periode=jour|semaine|mois&date=AAAA-MM-JJ (jour de référence ; aujourd'hui par défaut)
        // ou ?periode=dates&du=AAAA-MM-JJ&au=AAAA-MM-JJ (dates choisies dans le calendrier)
        rapports.MapGet("", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, ObtenirRapport obtenir, IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await obtenir.ExecuterAsync(Periode(periode, date, du, au, horloge), user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.RapportsVentes);

        // Horaires d'affluence : ventes encaissées par heure et par jour de la semaine, sur la même période que le rapport
        // ?employe=<id> (titulaire seul, ignoré sinon) et ?poste=<nom> : affluence d'un caissier ou d'un poste
        rapports.MapGet("/affluence", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, long? employe, string? poste,
                ObtenirAffluence obtenir, IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var a = await obtenir.ExecuterAsync(Periode(periode, date, du, au, horloge), employe, poste, user.UtilisateurId(), ct);
                return Results.Ok(new AffluenceDto(a.Periode.Du, a.Periode.Au, a.HeureDebut, a.HeureFin,
                    a.Jours.Select(j => new JourAffluenceDto(j.Jour, j.JoursComptes, j.Ventes, j.Moyennes, j.HeurePointe, j.HeureCreuse)).ToList(), a.Max, a.Ventes,
                    (a.Caissiers ?? []).Select(c => new CaissierPeriodeDto(c.Id, c.Nom)).ToList(), (a.Postes ?? []).ToList(), a.NomsReserves));
            })
           .ExigerPermission(Permissions.RapportsVentes)
           .GererErreursMetier();

        // Remises et dons de la période par caissier (titulaire seul) et par poste
        rapports.MapGet("/remises-dons", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, ObtenirRemisesDons obtenir, IHorloge horloge,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await obtenir.ExecuterAsync(Periode(periode, date, du, au, horloge), user.UtilisateurId(), ct);
                return Results.Ok(new RemisesDonsDto(r.ParCaissier?.Select(VersDto).ToList(), r.ParPoste.Select(VersDto).ToList(), VersDto(r.Total), r.NomsReserves));
            })
           .ExigerPermission(Permissions.RapportsVentes)
           .GererErreursMetier();

        // Par vendeur : chiffre d'affaires, remises, dons, bénéficiaires et ventes annulées (nominatif : titulaire seul)
        rapports.MapGet("/vendeurs", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, ObtenirVentesParVendeur obtenir, IHorloge horloge,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await obtenir.ExecuterAsync(Periode(periode, date, du, au, horloge), user.UtilisateurId(), ct);
                return Results.Ok(new VendeursDto(r.Vendeurs.Select(VersDto).ToList(), VersDto(r.Total)));
            })
           .ExigerPermission(Permissions.RapportsVentes)
           .ExigerTitulaire()
           .GererErreursMetier();

        // Durées de service à la caisse (script 220) : totale, sans attente, attente ; par caissier (titulaire seul), par poste et par motif
        rapports.MapGet("/durees", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, ObtenirDureesService obtenir, IHorloge horloge,
                ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await obtenir.ExecuterAsync(Periode(periode, date, du, au, horloge), user.UtilisateurId(), ct);
                return Results.Ok(new DureesServiceDto(r.ParCaissier?.Select(VersDto).ToList(), r.ParPoste.Select(VersDto).ToList(), VersDto(r.Total),
                    r.ParMotif.Select(m => new LigneMotifAttenteDto(m.Motif, m.Ventes, m.MoyenneAttente)).ToList(), r.NomsReserves));
            })
           .ExigerPermission(Permissions.RapportsVentes)
           .GererErreursMetier();

        // Patients bénéficiaires de remises ou de dons : liste nominative, droit de l'historique des patients en plus ; jamais gardée en cache
        rapports.MapGet("/remises-dons/patients", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, string? type, long? employe,
                int? page, int? taille, ListerBeneficiairesRemises lister, IHorloge horloge, ClaimsPrincipal user, HttpContext http, CancellationToken ct) =>
            {
                var r = await lister.ExecuterAsync(Periode(periode, date, du, au, horloge), type, employe,
                    Pharma.Application.Commun.DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                http.Response.Headers.CacheControl = "no-store";
                return Results.Ok(new BeneficiairesDto(new PageDto<PatientBeneficiaireDto>(
                    r.Page.Lignes.Select(b => new PatientBeneficiaireDto(b.PatientId, b.Patient, b.Chronique, b.Lien, b.Organisme, b.Ventes, b.Achats,
                        b.VentesRemise, b.Remises, b.VentesDon, b.Dons, b.Derniere, b.Caissiers, b.TypesRemises, b.TypesDons, b.Age)).ToList(),
                    r.Page.Total, r.Page.Numero, r.Page.Taille),
                    r.Caissiers.Select(c => new CaissierPeriodeDto(c.Id, c.Nom)).ToList(), r.NomsReserves, r.VentesSansPatient));
            })
           .ExigerPermission(Permissions.RapportsVentes)
           .ExigerPermission(Permissions.PatientsHistorique)
           .GererErreursMetier();

        // Accueil : ventes du jour comparées au même jour de la semaine précédente, arrêté à la même heure
        rapports.MapGet("/jour", async (ObtenirVentesDuJour obtenir, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var v = await obtenir.ExecuterAsync(user.UtilisateurId(), ct);
                return Results.Ok(new VentesDuJourDto(v.Jour, TimeOnly.FromTimeSpan(v.Heure), VersDto(v.Aujourdhui), v.JourReference, VersDto(v.Reference),
                    v.Marge is { } m ? new MargeBruteDto(m.ChiffreAffairesHt, m.CoutAchat, m.Montant, m.Taux) : null));
            })
           .ExigerPermission(Permissions.RapportsVentes);

        // Clôtures de la période, paginées et filtrées par le serveur (employé, poste, ecart=true : avec un écart seulement)
        rapports.MapGet("/clotures", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, string? employe, string? poste, bool? ecart,
                int? page, int? taille, ObtenirRapport obtenir, IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var r = await obtenir.CloturesPageAsync(Periode(periode, date, du, au, horloge), employe, poste, ecart == true,
                    Pharma.Application.Commun.DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new CloturesPageDto(new PageDto<ClotureRapportDto>(
                    r.Page.Lignes.Select(c => new ClotureRapportDto(c.Employe, c.Poste, c.OuverteLe, c.FermeeLe, c.Attendu, c.Compte, c.Ecart, c.Annulations,
                        c.Remises, c.Retours, c.EmployeId)).ToList(), r.Page.Total, r.Page.Numero, r.Page.Taille),
                    r.EcartsVisibles, r.Employes.ToList(), r.Postes.ToList()));
            })
           .ExigerPermission(Permissions.RapportsVentes);

        // ?format=pdf (ou rien) : PDF ; csv ou excel : fichier CSV ; tout autre format : 400
        rapports.MapGet("/export", async (string? periode, DateOnly? date, DateOnly? du, DateOnly? au, string? format, ExporterRapport exporter, IHorloge horloge, ClaimsPrincipal user, CancellationToken ct) =>
            {
                FormatExport f;
                switch (format?.Trim().ToLowerInvariant())
                {
                    case null or "" or "pdf": f = FormatExport.Pdf; break;
                    case "csv" or "excel": f = FormatExport.Excel; break;
                    default:
                        return Results.BadRequest(new ErreurDto($"Format d’export inconnu : {format} (pdf, csv ou excel).", "format"));
                }
                var choisie = Periode(periode, date, du, au, horloge);
                Pharma.Application.SecuriteBase.LimitesExport.ExigerPeriode(choisie.Du, choisie.Au, Pharma.Application.SecuriteBase.LimitesExport.JoursMaxRapport, "du rapport");
                var (contenu, nom) = await exporter.ExecuterAsync(choisie, f, user.UtilisateurId(), ct);
                return Results.File(contenu, f == FormatExport.Pdf ? "application/pdf" : "text/csv; charset=utf-8", nom);
            })
           .ExigerPermission(Permissions.RapportsVentes)
           .ExigerJetonExport(Pharma.Application.SecuriteBase.ObjetsExport.Rapport);

        // TVA d'achat à reverser par motif de sortie sans vente (titulaire)
        rapports.MapPut("/tva-sorties", async (TvaSortiesDto req, ModifierTvaSorties modifier, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await modifier.ExecuterAsync(new TvaSorties(req.Perime, req.Casse, req.Don), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerTitulaire();
    }

    private static PeriodeRapport Periode(string? periode, DateOnly? date, DateOnly? du, DateOnly? au, IHorloge horloge)
    {
        var aujourdhui = horloge.Aujourdhui;
        return string.Equals(periode, "dates", StringComparison.OrdinalIgnoreCase)
            ? PeriodeRapport.Choisie(du ?? aujourdhui, au ?? aujourdhui, aujourdhui)
            : PeriodeRapport.Calculer(Type(periode), date ?? aujourdhui);
    }

    private static TypePeriode Type(string? periode) => periode?.ToLowerInvariant() switch
    {
        "jour" => TypePeriode.Jour,
        "mois" => TypePeriode.Mois,
        _ => TypePeriode.Semaine
    };

    private static ActiviteVendeurDto VersDto(ActiviteVendeur v) =>
        new(v.EmployeId, v.Employe, v.Ventes, v.ChiffreAffaires, v.VentesRemise, v.Remises, v.VentesDon, v.Dons, v.Beneficiaires, v.AnnuleesVendues,
            v.MontantAnnuleesVendues, v.AnnuleesParLui, v.MontantAnnuleesParLui);

    private static LigneDureesDto VersDto(LigneDurees l) =>
        new(l.Libelle, l.EmployeId, l.Mesurees, l.MoyenneTotale, l.MoyenneSansAttente, l.VentesAttente, l.MoyenneAttente);

    private static LigneRemisesDonsDto VersDto(LigneRemisesDons l) => new(l.Libelle, l.EmployeId, l.Ventes, l.VentesRemise, l.Remises, l.VentesDon, l.Dons);

    private static SyntheseVentesDto VersDto(SyntheseVentes s) =>
        new(s.NombreVentes, s.ChiffreAffaires, s.PartOrganismes, s.CreditsAccordes, s.Remises, s.Annulations, s.Retours, s.MontantRetours,
            s.VentesMedicaments, s.VentesParapharmacie, s.Shp, s.DonsPartiels, s.RemisesAutomatiques, s.VentesPrestations);

    private static RapportActiviteDto VersDto(RapportActivite r)
    {
        return new(r.Periode.Type.ToString().ToLowerInvariant(), r.Periode.Du, r.Periode.Au, r.Periode.Libelle,
            VersDto(r.Synthese),
            r.Marge is { } m ? new MargeBruteDto(m.ChiffreAffairesHt, m.CoutAchat, m.Montant, m.Taux) : null,
            r.ParJour.Select(j => new VentesJourDto(j.Date, j.NombreVentes, j.ChiffreAffaires)).ToList(),
            r.TopProduits.Select(p => new ProduitVenduDto(p.Produit, p.Quantite, p.ChiffreAffaires)).ToList(),
            r.Clotures.Select(c => new ClotureRapportDto(c.Employe, c.Poste, c.OuverteLe, c.FermeeLe, c.Attendu, c.Compte, c.Ecart, c.Annulations, c.Remises, c.Retours, c.EmployeId)).ToList(),
            r.EcartsVisibles, r.Periode.ParSemaine,
            (r.Retours ?? []).Select(x => new RetourRapportDto(x.Ticket, x.DateVente, x.Vendeur, x.DateRetour, x.Poste, x.Employe, x.Produits, x.Montant,
                x.DetteDiminuee, x.DeduitDansLaPeriode, x.VendeurId, x.EmployeId)).ToList(),
            // « Pertes et dons » toujours affiché (décision du titulaire du 2026-12-14) : liste vide plutôt qu'absente quand la période n'a
            // aucune sortie ; sans le droit « rapports.marges » (marge absente), aucune valeur d'achat, même à 0
            VersDto(r.Sorties ?? [], valeurVisible: r.Marge is not null),
            r.Tva is { } t ? new TvaSortiesDto(t.Perime, t.Casse, t.Don) : null,
            r.ApresSorties is { } a ? new MargeApresSortiesDto(a.MargeBrute, a.PertesHt, a.TvaAReverser, a.Montant) : null);
    }

    private static SortiesRapportDto VersDto(IReadOnlyList<SortieSansVente> sorties, bool valeurVisible)
    {
        TotalSortiesDto T(TotalSorties t) => new(t.Cle, t.Perimes, t.Casses, t.Dons, t.Boites, valeurVisible ? t.Valeur : null);
        return new(T(SortiesRapport.Total("Total", sorties)),
            SortiesRapport.ParEmploye(sorties).Select(T).ToList(),
            SortiesRapport.ParProduit(sorties).Select(T).ToList(),
            sorties.Select(s => new SortieSansVenteDto(s.Date, s.Motif, s.Produit, s.Lot, s.Quantite, s.Valeur, s.Employe, s.Reference, s.EmployeId, s.TvaAchat, s.Unites)).ToList());
    }
}
