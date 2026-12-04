# Curseur de lecture de Logs

Le store de badges conserve le dernier ID acquitté dans
`feedarr:lastSeen:logs:v2`, avec la génération SQLite et une révision locale
pour les remises à zéro. L’ancienne clé `feedarr:lastSeen:activity` reste
disponible pour les versions antérieures. Le résumé utilise le curseur par ID
lorsqu’il reçoit `activitySinceId`. Les anciens clients peuvent encore utiliser
`activitySinceTs`.

## Migration

Si seul l’ancien timestamp existe, SQLite trouve le plus petit ID d’un Log à
cette seconde ou après et place le curseur juste avant cet ID. Les événements
de la dernière seconde acquittée peuvent donc être présentés une fois de plus.
C’est volontaire : l’ancien timestamp ne permet pas de savoir quels événements
de la même seconde avaient déjà été affichés. Lorsque toutes les lignes Logs
précèdent l’ancien timestamp, la migration prend la séquence SQLite actuelle.
Un ancien décalage d’horloge peut occasionner un rejeu supplémentaire entre les
IDs nouvellement couverts par ce préfixe et les timestamps déjà acquittés.

## Chargement et concurrence

La page renvoie une borne globale prise dans la même transaction de lecture que
les résultats. Elle couvre les Logs du snapshot complet, y compris ceux hors
filtre et hors page. Seule une réponse réussie d’un chargement encore valable
dans un onglet visible peut être acquittée. La découverte d’un ID plus récent
via le résumé provoque un nouveau chargement de Logs pendant sa consultation.
Le retour au premier plan recharge aussi la page. Aucun nouveau polling.

Les onglets partagent la borne via les événements de stockage et le canal
BroadcastChannel existant. Les acquittements sont monotones au sein d’une
génération et d’une révision. Un résultat demandé avec un ancien curseur peut
signaler la présence d’un nouveau Log, mais son agrégat compteur/couleur est
écarté. Le store demande alors un résumé au curseur courant après
l’acquittement, avec une relance si une requête était déjà en cours.

## Effacement et remplacement

Effacer Logs conserve la séquence SQLite, donc les insertions suivantes
dépassent toujours le curseur précédent. Un identifiant de génération est
initialisé par migration dans chaque base. Si le résumé détecte une génération
différente ou un curseur au-delà de la séquence courante, il repart de cette
séquence. Ce choix évite une avalanche de notifications pour les lignes
présentes dans la base restaurée ou remplacée. Les insertions suivantes
redeviennent éligibles.

Une restauration de configuration conserve le journal et son curseur. Une
restauration manuelle du fichier SQLite porte la génération de la sauvegarde.
Si elle a la même génération et que sa séquence a déjà rejoint l’ancienne
borne avant la première lecture, le client ne peut pas distinguer ce cas d’une
continuité normale. Pour une restauration manuelle de cette nature, effacer
la clé v2 et l’ancienne clé permet de repartir de zéro, ce qui peut réafficher
les lignes existantes. La fenêtre du cache serveur reste celle du lot B1.

Le calcul de secours est borné par la réponse de l’ancienne API. Sur un serveur
sans génération ni borne de chargement, l’acquittement global par ID n’est pas
disponible. Voir [les autres limites du repli](log-badge-fallback.md).
