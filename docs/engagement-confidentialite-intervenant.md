# Engagement de confidentialité de l'intervenant technique

> Texte de la **version 1**, à afficher et faire accepter dans l'espace « Mes interventions » du serveur central (lot « export »,
> décision du titulaire du 2026-12-13). **Version provisoire** : à faire relire par un juriste avant la mise en production.
>
> Sources des références, **lues le 2026-12-13 dans les PDF du Journal officiel** téléchargés depuis l'Algérie :
> - loi n° 18-07 du 10 juin 2018, JO n° 34 : articles 3, 40, 41, 60, 69, 73 et 74 cités ci-dessous ;
> - **loi n° 25-11 du 24 juillet 2025** (JO n° 48), qui modifie et complète la loi 18-07 : elle modifie les articles 3 et 6,
>   ajoute les articles 27 bis, 41 bis à 41 bis 3 et le titre V bis (articles 45 bis à 45 bis 14, matière pénale), et abroge les
>   articles 10 et 11. **Elle ne modifie aucun des articles cités dans l'engagement.**
>
> Points **non vérifiés** : l'article 417 de la loi n° 18-11 relative à la santé (cité seulement par des sources secondaires) et la
> version en vigueur de l'article 301 du code pénal. Le texte ci-dessous ne cite donc aucun montant de peine.

---

**Engagement de confidentialité de l'intervenant technique — version 1**

Je soussigné(e), **[nom et prénom]**, intervenant pour le compte de **[société]**, agréé(e) par l'éditeur de Tracodex, m'engage
ainsi pour toute intervention sur le matériel ou les logiciels d'une officine équipée de Tracodex.

**1. Objet.** Je n'interviens que pour la mission décrite dans l'intervention qui m'est affectée : réparation, remplacement,
installation ou mise à jour. Je ne fais rien d'autre sur le poste ou le serveur de l'officine.

**2. Données de l'officine.** Les données présentes sur le matériel appartiennent à l'officine, responsable de leur traitement au
sens de la loi n° 18-07 du 10 juin 2018. Elles comprennent des **données de santé**, que cette loi classe parmi les données
sensibles (article 3). Je m'interdis :
- de consulter ces données au-delà de ce qu'exige strictement la mission ;
- de les copier, exporter, photographier, transmettre ou emporter, sur quelque support que ce soit ;
- de me connecter à la base de données, ou d'utiliser un compte autre que le compte d'intervention fourni pour cette mission.

Conformément à l'article 41 de la loi n° 18-07, je ne traite ces données que sur instruction du responsable du traitement, sauf
obligation légale.

**3. Comptes et mots de passe.** Je n'utilise que le compte d'intervention temporaire ouvert par le titulaire. Je ne demande jamais
le mot de passe personnel du titulaire ou d'un employé, ni celui de la base de données. Si l'on me le donne, je ne l'utilise pas et
je le signale.

**4. Supports de données.** Je ne retire et je n'emporte aucun disque, aucune clé ni aucun matériel contenant des données sans
l'accord écrit du titulaire. Si un disque est remplacé, l'ancien reste à l'officine, ou il est détruit selon la procédure de
l'éditeur, en présence du titulaire.

**5. Traces.** Je suis informé(e) que mon intervention est journalisée, notamment au carnet des opérations prévu par l'article
41 bis 3 de la loi n° 18-07 : ouverture et fermeture du compte d'intervention,
connexions à la base de données, arrêt des services, copies du dossier des données. Le titulaire, et l'éditeur s'il m'a affecté
l'intervention, reçoivent un rapport.

**6. Incident.** Si je constate ou provoque un accès anormal aux données (copie, perte, vol, intrusion), je préviens
**immédiatement** le titulaire et l'éditeur.

**7. Secret professionnel et durée.** Je suis tenu(e) au secret professionnel sur tout ce dont j'ai eu connaissance, pendant mes
interventions et **après celles-ci, sans limite de durée** (article 40 de la loi n° 18-07).

**8. Sanctions.** Je suis informé(e) que tout manquement peut entraîner le retrait de mon agrément et une action en responsabilité.
Il peut aussi m'exposer aux sanctions pénales de la loi n° 18-07, notamment :
- l'article 60, pour qui laisse des personnes non habilitées accéder aux données ;
- l'article 69, pour qui, même par négligence, cause ou facilite l'usage abusif ou frauduleux des données, ou les communique à des
  tiers non habilités.

La tentative est punie comme l'infraction elle-même (article 73), et les peines sont doublées en cas de récidive (article 74). La
révélation d'un secret confié dans le cadre de la santé relève en outre de l'article 301 du code pénal.

Accepté le **[date et heure]**, pour la version **[n°]** du présent engagement.

☐ J'ai lu et j'accepte cet engagement.

---

## Où il est appliqué (2026-12-13)

- **Serveur central** (script `database/migration/cloud/132_engagement_confidentialite_intervenant.sql`) : la version 1 est gardée en base (texte gabarit, empreinte
  SHA-256 du gabarit, date de publication). Le texte du gabarit est celui ci-dessus, sans la case à cocher (c'est l'écran qui la porte), et sans les points à faire
  valider ; un test (`tests/Pharma.Cloud.Tests/RappelNomenclatureEtEngagementTests.cs`) vérifie que les mots sont identiques à ce document.
- **Portail, « Mes interventions »** (`InterventionsTechnicien.razor`) : le technicien saisit sa société (le compte n'en a pas), lit le texte exact rempli, coche
  « J'ai lu et j'accepte cet engagement ». Le serveur recalcule le texte et son empreinte SHA-256 ; l'acceptation est liée à cette empreinte (loi 26-02, signature
  électronique simple) et gardée sans pouvoir être modifiée ni effacée. Tant que la version en vigueur n'est pas acceptée, le technicien ne voit pas ses interventions
  et l'éditeur ne peut pas lui en affecter.
- **Sur le poste de l'officine** : non appliqué (hors du lot). L'engagement n'est demandé qu'au technicien du portail.
- Le point 3 ci-dessous (valeur d'une acceptation électronique, ou signature manuscrite exigée) reste à trancher par le juriste.

## Points à faire valider par le juriste

1. Le texte consolidé de la loi 18-07 après la loi 25-11 (articles cités inchangés d'après la lecture du 2026-12-13), et l'éventuel
   texte réglementaire d'application de l'article 41 bis 3 (carnet des opérations).
2. L'application des articles 60 et 69 à un intervenant technique, et la mention de l'article 301 du code pénal.
3. La valeur d'une **acceptation électronique** (case cochée et journalisée), ou l'exigence d'une signature manuscrite.
4. Le sort d'un disque remplacé (garde à l'officine ou destruction, et sous quelle preuve).
5. La nécessité d'une version **en arabe**.
