using Npgsql;
using Pharma.Cloud.Api.Patients;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib, statistiques (script central 101) sur une base centrale jetable : la lecture des réservations terminées de l'officine rend l'auteur de la fin
/// (employé avec son identifiant local, échéance, signalement, patient), jamais une réservation active ni celle d'une autre officine, respecte la fenêtre, et ne contient
/// aucune donnée du patient. Les règles fines sont essayées par le test SQL 101.
/// </summary>
public sealed class ReservationsTermineesBaseTests
{
    private static readonly Guid Officine = Guid.Parse("0c5c5c5c-0000-0000-0000-000000000101");
    private static readonly Guid Autre = Guid.Parse("0c5c5c5c-0000-0000-0000-000000000102");
    private static readonly string Certificat = new string('b', 63) + "1";

    private static async Task Executer(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    [FactBaseCentrale]
    public async Task Route_poste_rend_l_auteur_de_la_fin_pour_cette_officine_seulement()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Executer(db, $$"""
            INSERT INTO officine (id, libelle) VALUES ('{{Officine}}', 'Officine 101'), ('{{Autre}}', 'Officine 101 bis');
            INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES ('{{Certificat}}', '{{Officine}}', 'principal', '1011', now() + interval '1 year');
            DO $$
            DECLARE d uuid; n integer;
            BEGIN
                FOR n IN 1..5 LOOP
                    INSERT INTO patient_dossier (ref_externe, pseudonyme, prenom, nb_choix, avertissement_version, efface_avant)
                    VALUES ('essai101b' || n, 'essai101bpseudo' || n, 'Essai', 1, 1, now() + interval '1 day') RETURNING id INTO d;
                    INSERT INTO patient_reservation (dossier_id, officine_id, role, code_hmac, expire_le)
                    VALUES (d, CASE WHEN n = 5 THEN '{{Autre}}'::uuid ELSE '{{Officine}}'::uuid END, 'principale', sha256(convert_to(gen_random_uuid()::text, 'UTF8')), now() + interval '1 hour');
                END LOOP;
            END $$;
            WITH r AS (SELECT id, row_number() OVER (ORDER BY officine_id = '{{Autre}}', id) AS n FROM patient_reservation WHERE officine_id = '{{Officine}}' OR officine_id = '{{Autre}}')
            UPDATE patient_reservation p SET etat = CASE WHEN r.n = 2 THEN 'expiree' ELSE 'annulee' END,
                fin_auteur = CASE r.n WHEN 1 THEN 'employe' WHEN 2 THEN 'echeance' ELSE 'patient' END,
                fin_employe = CASE WHEN r.n = 1 THEN 7 END, fin_le = now() - interval '1 hour'
            FROM r WHERE p.id = r.id AND r.n IN (1, 2, 5);
            """);
        var r = await PatientsPoste.ReservationsTermineesAsync(db, Officine, Certificat, null, CancellationToken.None);
        Assert.Equal(2, r.Reservations.Count);
        Assert.Contains(r.Reservations, x => x is { Etat: "annulee", FinAuteur: "employe", FinEmploye: 7 });
        Assert.Contains(r.Reservations, x => x is { Etat: "expiree", FinAuteur: "echeance", FinEmploye: null });
        // fenêtre : une date de départ future exclut tout
        var apres = await PatientsPoste.ReservationsTermineesAsync(db, Officine, Certificat, DateTimeOffset.UtcNow.AddMinutes(10), CancellationToken.None);
        Assert.Empty(apres.Reservations);
        // le DTO ne porte aucune donnée du patient
        Assert.DoesNotContain(typeof(Pharma.Shared.ReservationTermineeQaribCentralDto).GetProperties(), p => p.Name is "Prenom" or "CodeFin" or "Lignes" or "Code");
    }
}
