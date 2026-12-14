// Écrans du serveur central (lot S7.1, docs/ecrans-central.md). Processus et port distincts du serveur central (5090) ;
// développement : https://127.0.0.1:5094 (refus de démarrer hors boucle locale). Secrets : variables d'environnement seulement.
// Sans console (service Windows « Tracodex Central Ecrans »), l'encodage de la console ne peut pas être réglé : sans effet sur le service
try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch (IOException) { }
return await Pharma.Cloud.Web.ServeurEcrans.LancerAsync(args);
