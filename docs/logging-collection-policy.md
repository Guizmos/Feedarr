# Politique de collecte · L3

La configuration est enregistrée dans la clé `logging` des paramètres
existants. Un document historique contenant uniquement `minimumLevel`
hérite des choix du catalogue et démarre à la version 0. Le startup reconstruit
un snapshot immuable à partir de ce document. Chaque écriture compare la
version dans la transaction SQLite, enregistre la nouvelle version, puis
publie le snapshot d’un seul échange en mémoire après le commit.

## Contrat HTTP

- `GET /api/settings/logging` conserve le niveau permanent et l’état du
  diagnostic. Il expose également `version`, `families` et `events`.
- `GET /api/settings/logging?includePolicy=true` ajoute la politique
  résolue avec la version appliquée, les niveaux effectifs et les motifs de
  verrouillage. Les états de famille `enabled`, `partial` et `disabled`
  décrivent l’activation parmi les événements collectables, indépendamment
  de la gravité. Le champ `configurable` distingue les choix modifiables
  des événements protégés qui restent inclus dans le total collectable.
- `GET /api/settings/logging/catalog` renvoie les métadonnées publiques de L2.
- `PUT /api/settings/logging` accepte le niveau permanent seul, comme
  auparavant. Sans version, cette écriture historique modifie uniquement le
  niveau et préserve les choix enregistrés. Pour modifier une famille ou un
  événement, fournir la version lue précédemment et le dictionnaire à
  remplacer. Une propriété omise est conservée. Un dictionnaire vide
  supprime ses exceptions. Une version devenue obsolète donne HTTP 409.
- `PUT /api/settings/logging` avec `version` et `resetToDefaults: true`
  revient au seuil Information et efface les choix de famille et d’événement.
  Le diagnostic temporaire en cours conserve sa date de fin.
- `POST /api/settings/logging/diagnostic` et
  `DELETE /api/settings/logging/diagnostic` gardent leur contrat. Une
  modification du diagnostic avance aussi la version de configuration.
  Son expiration ne provoque aucune écriture.

Les IDs inconnus, les destinations non collectables et les événements
protégés sont refusés à la sauvegarde. Les événements facultatifs prennent
d’abord la valeur de leur exception individuelle, puis celle de leur
famille, puis le défaut. La gravité et les règles de projection sont ensuite
appliquées. Debug ou Trace temporaire peut abaisser le seuil d’une projection
activée. Le test d’expiration utilise l’horloge en mémoire.

## Périmètre d’application

Les projections ILogger déjà autorisées appliquent la politique dès L3. Elles
utilisent les mêmes couples catégorie/template et les mêmes règles de
confidentialité, de déduplication et d’admission dans le buffer. Les
diagnostics admis avant une modification peuvent terminer leur écriture.
Les préférences ne modifient pas les lignes déjà persistées ni leurs badges.

## Producteurs directs · L4

Les producteurs directs facultatifs appliquent le seuil permanent et les mêmes
règles d’activation que les projections. Le diagnostic temporaire ne modifie
pas leur seuil. Leur état API porte désormais `enforced: true`.

| Producteur | Sites raccordés |
|---|---:|
| ArrAppsController | 7 |
| ArrController | 8 |
| SourcesController | 16 |
| MaintenanceController, y compris le nettoyage d’historique | 11 |
| PostersController | 4 |
| PosterFetchService | 9 |
| **Total** | **55** |

L’admission lit le snapshot courant avant l’évaluation des arguments de la
méthode d’écriture. Une fois admise, l’écriture garde la décision de ce snapshot,
y compris si un réglage change juste avant l’insertion. Les appels refusés ne
formatent pas le message, ne sérialisent pas leurs données et n’ouvrent pas la
base. Une insertion réellement effectuée reste le seul cas qui invalide le
résumé pour ce chemin.

Les deux audits SQL restent protégés et conservent leurs transactions. Les neuf
sites Historique restent indépendants. La console suit ses filtres existants et
les 45 candidats du catalogue restent hors collecte. Les ensembles
d’identifiants des écritures directes et des projections sont distincts.
Deux étapes d’une même opération peuvent continuer de produire deux événements
distincts, par exemple l’échec technique d’une synchro Arr et son bilan lors de
l’activation d’une application.

Les identifiants sélectionnent la politique à l’émission. Ils ne sont pas ajoutés
à `data_json` dans ce lot. Les messages, le contenu des données structurées,
leur recherche existante et le sens de `event_type` restent identiques. Une
identité persistée pourrait servir plus tard à filtrer ou traduire les lignes
déjà collectées. Elle demanderait un contrat JSON rétrocompatible et une
gestion explicite des lignes déjà présentes.

Les réglages sont appliqués à chaud dans le processus qui les sauvegarde. Un
autre processus pointant sur le même fichier doit recharger sa configuration
pour appliquer les préférences.
