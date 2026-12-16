# Ce qu'il reste à prendre du logiciel C (2026-12-16)

> Étude interne : le logiciel C a été étudié à partir de la sauvegarde de sa base, sur la clé USB de l'officine (14 et 15/12/2026).
> Détail des constats et des preuves : étude comparative du relevé à l'officine du 2026-12-14, dans `docs/taches/` (hors dépôt).
> Déjà repris : durée minimale de péremption à la réception (script 255), vente au détail (scripts 256 et 257).
> Chaque point se traite un par un, après le « go » du titulaire.

| Priorité | Ce qui reste | État |
|---|---|---|
| Haute | Lien direct avec la base CHIFA_OFFICINE | Bloqué : attend le relevé à l'officine (liste de relevé de l'étude) |
| Haute | Contrôle médical Chifa (quantité accordée ou rejetée) | Bloqué : les données viennent de la base CHIFA_OFFICINE (relevé) |
| Haute | Tarif de référence et PPA datés (historique) | À décider : date qui fait foi (prescription, délivrance ou facture) et source des tarifs datés |
| Haute | Chèque client : numéro, banque, date et tireur, puis le cas du chèque revenu impayé | **Fait** (2026-12-16 : scripts 258 et central 142 ; `docs/regles-metier.md` « Chèque client ») |
| Haute | Numéro de facture Chifa propre à chaque organisme et à chaque année (risque de doublon) | À confirmer : la numérotation de CHIFA-Officine par organisme et par année n'est qu'une hypothèse de l'étude |
| Moyenne | Pièce d'identité de l'assuré et de l'ayant droit | À décider : donnée personnelle (où la garder, envoi au central, durée) |
| Moyenne | Posologie et durée de traitement pour tout produit Chifa, avec contrôles min / max | À décider : sens des réglages 3 / 10 / 30 jours (non confirmé) |
| Moyenne | Facture proforma | À décider : numérotation, durée de validité, mentions |
| Moyenne | Paie et avances du personnel | À décider : périmètre (bulletins, cotisations) et règles |
| Moyenne | CVM / MDN complet | À décider : règles de la caisse militaire à confirmer |
| Moyenne | Montant reçu et rendu gardés avec la vente ; comptage de la caisse par coupure à l'ouverture | Montant reçu et rendu gardés (2026-12-16, script 259). **Fait** (2026-12-16, script 260) : fond réglé par poste, confirmé ou corrigé par le vendeur, comptage par coupure facultatif, correction signalée au titulaire |
| Basse | Plusieurs prix par client, désignation en arabe, plusieurs dépôts, stock à une date passée | À décider : choix fonctionnels pour chacun |

## Chèque client : décisions du titulaire (2026-12-16)

- À la caisse, le numéro, la banque, la date et le tireur du chèque sont obligatoires.
- Le paiement par chèque exige une fiche patient.
- Un chèque revenu impayé redevient une dette du patient, rattachée à la vente payée par ce chèque. Le montant sort du compte
  bancaire à la date du rejet.
- L'impayé ne se déclare que sur un chèque déjà remis en banque.
- Pas de reprise d'anciens chèques : rien n'est encore en production (développement et recette seulement).
