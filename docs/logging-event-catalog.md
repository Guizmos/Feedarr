# Catalogue de journalisation · L2

Le catalogue décrit les destinations et niveaux existants. La lecture se fait via
`DiagnosticEventCatalog.ReadFamilies()` et `ReadCatalog()`. Ces méthodes
renvoient un contrat immuable, utilisable par une future API. Les identifiants
et les clés de traduction sont stables. Les libellés et les descriptions
sont disponibles en français et en anglais. Le contrat ne contient ni template,
ni chemin source, ni valeur de diagnostic.

| Famille | Événements distincts | Collectables dans Logs | Candidats | Protégés |
|---|---:|---:|---:|---:|
| Sources et indexeurs | 15 | 10 | 5 | 0 |
| Synchronisation RSS | 12 | 1 | 4 | 7 |
| Arr et demandes | 18 | 14 | 4 | 0 |
| Posters | 20 | 14 | 6 | 0 |
| Matching et métadonnées | 4 | 0 | 4 | 0 |
| Services externes | 6 | 2 | 4 | 0 |
| Téléchargements et releases | 6 | 0 | 6 | 0 |
| Maintenance et stockage | 20 | 15 | 4 | 3 |
| Sécurité et démarrage | 11 | 0 | 3 | 8 |
| Système et notifications | 6 | 0 | 5 | 1 |
| **Total** | **118** | **56** | **45** | **19** |

Deux audits transactionnels comptent à la fois parmi les événements
collectables et protégés. Les autres protections couvrent Historique ou les
signaux opérationnels de la console. « Protégé » décrit la politique destinée
aux futurs réglages. Le catalogue ne change pas les filtres de console ou la
gravité minimale appliqués actuellement.

Les **57 sites directs** de Logs correspondent à 34 événements, dont les deux
audits SQL. Les **26 sites de diagnostic** correspondent à 22 événements et
25 couples catégorie/template stricts. Les templates terminaux du worker posters distinguent trois résultats selon
leur gravité. L’arrêt immédiat peut être Information, Warning ou Error.
L’épuisement des tentatives peut être Warning ou Error. La règle runtime existante continue de décider
la gravité et le provider continue d’autoriser uniquement les couples exacts.
La colonne `TemporaryDiagnostic` décrit la projection SQLite. Elle ne modifie
pas les filtres de console.

[Correspondance des sites A0/L1 avec les identifiants](logging-event-sites.csv).
Les coordonnées des entrées inchangées restent celles de l’audit d’origine.
Les entrées modifiées par L1 utilisent les coordonnées L1. Les familles console
regroupent les traces de même fonction. Certains groupes restent volontairement
larges lorsqu’aucune extension précise de collecte n’est prévue. Un candidat
reste un événement de console et n’est jamais inscrit par défaut dans la liste
d’autorisation SQLite.

Les futurs réglages pourront associer une décision à un identifiant de famille
ou d’événement. Les champs `DefaultActivation` et `Required` décrivent le
comportement existant et les protections attendues. Cette étape introduit
uniquement les métadonnées et le contrat de lecture.
