# Badge Logs en mode de secours

Le résumé `/api/badges/summary` compte tous les événements Logs non lus et
éligibles, selon les préférences Badge. Le paramètre historique `activityLimit`
ne borne plus ce calcul.

Si le serveur ne propose pas le résumé, le client utilise
`/api/activity?scope=logs&limit=200` avec la limite configurée par l’appelant.
Ce mode compte uniquement les lignes renvoyées par le serveur. Il peut donc
sous-estimer le nombre de non-lus et manquer une gravité située hors de la
fenêtre. Sur un ancien serveur qui ignore `scope`, les lignes de synchronisation
sont exclues localement et peuvent aussi réduire la couverture de la fenêtre.
Si la lecture des préférences échoue, le mode de secours n’affiche aucun badge.
Lorsque seuls certains réglages manquent dans une réponse valide d’un ancien
serveur, les valeurs par défaut s’appliquent aux réglages manquants.
