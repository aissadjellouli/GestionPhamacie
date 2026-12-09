namespace Pharma.Desktop.Services;

/// <summary>
/// Menu de gauche réduit aux pictos (« « » réduit, « » » rouvre ; demande du titulaire du 2026-12-08), transmis aux GroupeMenu du menu :
/// menu réduit, un clic sur un groupe rouvre le menu au lieu de replier le groupe. Choix retenu pour chaque employé tant que le poste est
/// ouvert (EtatMenus, clé <see cref="Cle"/>), commun aux menus des domaines et des Réglages ; la Caisse garde le sien.
/// </summary>
public sealed class RepliMenu(bool reduit, Action rouvrir)
{
    public const string Cle = "menu:reduit";

    public bool Reduit => reduit;

    public void Rouvrir() => rouvrir();
}
