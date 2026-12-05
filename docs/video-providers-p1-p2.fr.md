# Fournisseurs vidéo V2

## Absence d’affiche et preuves d’identité

L’audit local du 5 décembre 2026 a relevé 210 releases sans affiche servable, dont 10 avec le motif vidéo d’absence après acceptation. Aucune de ces dix releases ne disposait d’un IMDb ID corroboré localement.

La publication distingue une absence confirmée des réponses invalides, échecs HTTP, quotas, délais, erreurs réseau et erreurs de téléchargement. Une vérification locale couvre les affiches portées par la release ou son entité et les originaux du store. Les diagnostics d’absence conservent l’identité typée et les résultats des vérifications. Les identifiants externes présents dans les réponses TMDB et TVMaze déjà récupérées sont journalisés après vérification de l’ID fournisseur.

Les colonnes media_entities.imdb_id et media_entities.tvdb_id peuvent accueillir des liens corroborés lors d’une publication réussie. Il faudrait transmettre la preuve avec l’identité typée dans la transaction existante, relire la révision de matching et conserver la valeur en cas de réponse incomplète. Les conflits et les correspondances non uniques doivent rester visibles et bloquer la réutilisation. Une assertion RSS seule ne constitue pas cette preuve. Pour une première publication échouée, un diagnostic de tentative est préférable à une écriture dans l’identité canonique. Ce lot ne change pas la persistance des liens externes.

## TheTVDB v4

TheTVDB est optionnel et désactivé par défaut. La clé doit être autorisée pour le projet. Un PIN est nécessaire pour une clé relevant du modèle abonné. Le jeton, les réponses de métadonnées et les résultats de recherche sont conservés en mémoire pour une durée limitée. Le client retourne les octets d’affiche à son appelant sans les écrire sur disque.

Les modalités de licence dépendent du modèle d’accès et de l’accord applicable au projet. La documentation recommande la mise en cache pour certains usages. Les conditions publiques ne donnent pas une autorisation générale d’archiver ou de redistribuer les données. Elles ne couvrent pas les droits sur les images. Vérifier l’accord applicable et les droits des visuels avant d’activer une publication ou un stockage durable. Toute future vue affichant des métadonnées TheTVDB devra montrer l’attribution et le lien direct.

[Documentation officielle v4](https://thetvdb.github.io/v4-api/) · [Licence et attribution](https://www.thetvdb.com/api-information) · [Conditions d’utilisation](https://www.thetvdb.com/tos) · [Recommandations de cache](https://github.com/thetvdb/v4-api#caching)
