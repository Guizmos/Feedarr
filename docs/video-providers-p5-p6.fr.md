# Affiches automatiques TheTVDB et OMDb

## P5 · TheTVDB

Le moteur conserve l’identité vidéo choisie par V2. TheTVDB peut fournir l’image après une absence explicite chez TMDB ou TVMaze et, lorsque Fanart s’applique, après son absence confirmée ou le rejet HTTP 401 de ses identifiants. Le rejet reste journalisé et comptabilisé comme un échec d’authentification. Un quota, une erreur temporaire, une réponse invalide, un conflit d’identité ou un téléchargement échoué bloquent la chaîne. Une affiche locale disponible ou une réutilisation corroborée pour la même identité canonique évite les appels complémentaires. Les identités manuelles sont protégées.

TheTVDB reçoit un TVDB ID confirmé, un IMDb ID déjà associé à l’identité canonique ou l’ID TMDB canonique pour une recherche inverse exacte. La recherche inverse exige un résultat unique du type vidéo attendu dont la fiche pointe explicitement vers le même ID TMDB. Si ce lien rend Fanart applicable, Fanart conserve la priorité. Les liens externes corroborés sont conservés dans la transaction de publication. Les valeurs contradictoires restent exclues. Aucune campagne d’enrichissement des identités existantes n’est exécutée.

## P6 · OMDb

OMDb intervient uniquement quand TheTVDB est désactivé, ne s’applique pas, confirme l’absence d’affiche ou rejette les identifiants lors de la connexion. Un IMDb ID corroboré reste nécessaire dans tous les cas et l’appel utilise le budget automatique de P3. Les recherches concurrentes d’une même identité sont mutualisées. SQLite conserve uniquement la clé technique de tentative, le motif contrôlé et la prochaine échéance. L’absence confirmée, le quota ou le conflit entraînent un délai de 24 h. Les autres échecs et les résolutions non applicables sont différés d’une heure. Les réponses et les octets de recherche suivent les mécanismes de cache transitoire existants.

Les deux recours utilisent l’activation et la clé API des réglages Métadonnées. Les droits d’affichage et de stockage des images restent applicables. La provenance de l’affiche est enregistrée séparément de l’identité canonique. [Réglages et droits applicables](video-providers-p4.fr.md) · [API v4 TheTVDB](https://thetvdb.github.io/v4-api/) · [Conditions TheTVDB](https://www.thetvdb.com/tos) · [Conditions OMDb](https://www.omdbapi.com/legal.htm)

## P7 · Validation avec les API réelles

Sur des copies isolées, Norbert et Jean : Le Défi a conservé son identité TMDB `111777` et publié une affiche TheTVDB `266495` malgré un HTTP 401 de Fanart. Le rétro-fetch a reproduit la publication.

Le film You're Invited to Mary-Kate & Ashley's Camp Out Party a été ajouté au corpus par son titre et son année. Lors du rétro-fetch, V2 a retenu TMDB `204646` et corroboré `tt0177397`. TheTVDB a publié en priorité sur la première copie. Sur une copie neuve où TheTVDB était désactivé, OMDb a publié avec une seule requête automatique. Pour les deux fournisseurs, la provenance et le fichier publié ont été vérifiés et une seconde release a réutilisé l’affiche sans appel externe.
