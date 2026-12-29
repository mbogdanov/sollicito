# ADR-0025 : une base sans donnée n'efface aucune sauvegarde, et une base disparue se demande au lancement

- **Statut** : acceptée ; la mise en place par un seul renommage, d'une base absente seulement, et la question posée même sans copie utilisable, décidées par le pilote le 2026-12-28 ; le bouton par défaut, la question sans copie utilisable et les textes de l'écran validés mot pour mot par le mainteneur le 2026-12-29
- **Date** : 2026-12-28
- **Précise** : [ADR-0008](0008-sauvegardes-de-la-base.md) (la copie du jour et la rotation d'une base vide, l'adoption d'un dossier choisi, une base neuve au lancement) ; [ADR-0012](0012-restauration-d-une-sauvegarde.md) (le renommage, écarté pour une base présente, retenu pour une base absente) ; [ADR-0024](0024-restauration-au-lancement.md) (la question du lancement, étendue à une base disparue, et « Repartir d'une base vide »)

## Contexte

Quand `sollicito.db` n'existe plus, effacé par erreur ou par un outil de nettoyage, Sollicito en créait un vide et s'ouvrait sans rien dire. À la fermeture, il refaisait la copie du jour à partir de lui : celle qui portait les données devenait vide. La rotation effaçait ensuite, une à une, les copies des autres jours.

Une réinstallation de Windows le même jour, sous le même nom de poste et le même compte, avait le même effet : l'identifiant d'une installation vient du nom du poste et du dossier de données (ADR-0008), et choisir de nouveau son dossier de sauvegardes y remplaçait la copie du jour.

Relevés du 2026-12-28, sur SQLite 3.53.3 :

- **Le remplacement de l'ADR-0012 n'admet pas une base absente** : il n'ouvre jamais un fichier qu'il faudrait créer, et échoue par `SQLITE_CANTOPEN`.
- **Un journal resté d'une base disparue se rejoue sur la copie mise à sa place** : un journal `-wal` y remet les données de la base disparue, un journal `-journal` y remet ses pages d'avant. Un arrêt brutal, suivi de l'effacement du seul fichier de la base, laisse un tel journal.
- **Quand les migrations créent une base neuve**, SQLite efface lui-même ces journaux orphelins, sans les rejouer.

## Décision

### Une base sans aucune donnée n'efface aucune sauvegarde

Si le dossier garde déjà une copie du jour de cette installation, de ce jour ou d'un autre, une base sans donnée n'en remplace aucune, n'en ajoute aucune, et ne lance pas la rotation. C'est une réussite : aucune alerte. Sans aucune copie du jour, elle fait la sienne, comme à une première installation. La première donnée remet les copies et la rotation en marche.

- **Sans donnée** : aucune table du fichier ne porte de ligne, hors celles de SQLite et des migrations. Les tables se lisent dans le schéma : celle d'une migration à venir compte d'office. Une base dont on a supprimé les candidatures garde ses entreprises : elle n'est pas sans donnée, et se copie. Une copie qui ne se relit pas est une copie manquée : rien ne se remplace, l'alerte paraît, et l'essai suivant la refait. Au lancement, elle compte parmi les copies qui n'ont pas pu se lire, et la suivante s'essaie.
- **La copie s'écrit et se vérifie quand même**, sous son nom provisoire, puis s'efface au lieu de prendre son nom. Elle est l'instantané où se lit l'absence de donnée : une saisie faite entre-temps ne se perd pas. Elle prouve aussi qu'on peut écrire dans un dossier choisi, qui est donc adopté sans qu'aucune de ses copies ne change.
- **L'écran** ne dit pas qu'une copie s'est faite : l'état des sauvegardes porte `copiesGardeesTellesQuelles`.

### Une base disparue pose la question, au lancement

Quand le fichier de la base n'existe pas, et qu'au moins une copie de cette installation est là ou que le dossier choisi pour elles ne se lit pas, le lancement s'arrête avant de rien créer, et la recherche de l'ADR-0024 se mène avec ses règles : mêmes copies candidates, même vérification, mêmes avertissements quand une copie plus récente ou le dossier choisi n'a pas pu se lire, avec des phrases à part : celles de l'ADR-0024 disent « annulez », et ce dialogue n'a pas de bouton « Annuler ». Une règle s'y ajoute : une copie sans aucune donnée se passe, comme une copie abîmée. Elle ne rendrait rien, et, plus récente, elle cacherait celle qui porte le suivi : la copie du premier lancement d'une réinstallation, par exemple. Une copie partie ou réécrite entre la liste et sa lecture, une clé débranchée par exemple, compte parmi celles qui n'ont pas pu se lire. Si une copie se vérifie, un dialogue de Windows donne sa date et demande :

- **« Restaurer »** : la copie devient la base, et la fenêtre s'ouvre dans le même lancement. C'est le bouton par défaut quand tout s'est lu : il n'y a plus de base à perdre, et la copie proposée est bien la plus récente.
- **« Ouvrir une base vide »** : Sollicito crée la base comme à une première installation, et les copies ne changent pas tant que rien ne s'y enregistre.
- **« Fermer Sollicito »**, montré, et choisi par défaut, seulement si une copie plus récente ou le dossier choisi n'a pas pu se lire. Une vieille copie restaurée d'un appui sur Entrée porte des données : à la sauvegarde suivante, une fois la clé rebranchée, elle remplacerait la bonne copie du même jour.
- **Le dialogue fermé**, par ce bouton, la croix ou Échap : Sollicito s'arrête, sans message, code de sortie 1. Rien n'est créé, et la question revient au lancement suivant.

**Un fichier de base de zéro octet vaut une base disparue.** Sollicito le crée lui-même quand la base est effacée pendant qu'il est ouvert : la requête suivante la rouvre, et SQLite recrée le fichier, vide. Il s'efface au lancement, sous le verrou du dossier, avant le test d'existence. Il ne porte rien, et SQLite n'y rejoue aucun journal (essai du 2026-12-29). Gardé, il passait pour une base à mettre à jour : aucune question, et la copie d'avant la dernière mise à jour se refaisait vide.

**Si la restauration échoue**, le message ne dit pas que la base n'a pas changé, puisqu'elle n'est plus là. **Si la base restaurée disparaît de nouveau** avant que la fenêtre s'ouvre, Sollicito n'en crée pas une vide : il dit qu'il n'a pas pu s'ouvrir, et la question revient au lancement suivant.

**Si aucune copie ne peut la rendre**, la même question se pose, sans « Restaurer » : « Fermer Sollicito », par défaut, ou « Ouvrir une base vide ». Son texte dit pourquoi : le dossier choisi n'a pas pu se lire, et il faut rebrancher son support ; sinon, une copie au moins n'a pas pu se lire (fichier tenu, place qui manque), et relancer Sollicito la fait réessayer : la dire absente serait faux ; sinon, aucune sauvegarde n'est utilisable, qu'elles soient sans donnée, abîmées, étrangères ou plus récentes que l'exe. Fermer ne crée rien, et la question revient.

Le critère « mêmes règles que #96 » se précise donc ici : la recherche, les copies candidates et les avertissements sont les mêmes, mais pas l'issue sans copie. Devant une base abîmée, Sollicito le dit et s'arrête, parce qu'il reste une base à sauver, qu'une base vide remplacerait. Quand elle a disparu, il n'y en a plus : s'arrêter sans autre choix interdirait Sollicito pour toujours à qui a perdu sa clé, et s'ouvrir sans rien dire cacherait la perte.

**Une première installation**, sans copie ni dossier choisi, ne demande rien, comme un dossier qui ne garde que les copies d'autres postes.

Seule la fenêtre demande cet arrêt : l'API lancée seule, qui n'a pas de dialogue, crée une base vide, et la première règle garde les copies.

### La copie prend la place d'une base absente par un seul renommage

L'ADR-0012 écarte le renommage pour remplacer une base présente : il en faudrait deux, un arrêt entre eux laisserait l'utilisateur sans base, et un journal resté se rejouerait sur l'autre fichier. Ici, la base est déjà absente, et un seul renommage suffit. Dans l'ordre, après le oui :

1. la copie choisie se recopie et se vérifie de nouveau, comme pour toute restauration (ADR-0012) ;
2. la copie de travail se pousse sur le disque ;
3. si la base est réapparue, rien ne se remplace : ni elle ni ses journaux ne changent, et la restauration échoue ;
4. les journaux orphelins s'effacent (`-journal`, `-wal`, `-shm`) ;
5. la copie de travail prend le nom de la base, sans jamais écraser un fichier.

Un fichier qu'un antivirus tient un instant se reprend, comme pour les autres copies. Il n'y a pas de copie d'avant : rien à copier. La base passe en mode WAL au démarrage qui suit, par la branche de l'ADR-0008 qui y met toute base restée dans un autre mode. `CopieDeLaBase.RemplacerAsync` ne change pas.

| Arrêt pendant | Ce qui reste | Au lancement suivant |
| --- | --- | --- |
| la copie de travail, sa vérification | la copie de travail | retirée ; base absente ; la question revient |
| l'effacement des journaux, ou juste après | la copie de travail, des journaux en moins | retirée ; base absente ; la question revient |
| juste après le renommage | la base entière, pas encore en WAL | la fenêtre s'ouvre, sans question |

### Ce que les journaux en disent

La base sans donnée dont les copies restent telles quelles, la base disparue, puis ce que l'ADR-0024 dit déjà. Ni chemin, ni nom de copie, ni donnée.

## Alternatives écartées

- **Créer un fichier vide, puis le remplacer par l'API de sauvegarde** : un arrêt entre les deux laisse un fichier vide, que le lancement suivant ouvre sans poser la question.
- **Garder la copie d'une base vide, un jour de plus, sans rotation** : ces copies vides deviendraient les plus récentes, et la rotation, reprise à la première donnée, chasserait les bonnes.
- **Comparer la base à la copie en place, et ne garder que la mieux remplie** : il faudrait ouvrir les copies sur leur support, et une base qui a perdu une partie de ses données légitimement ne se sauvegarderait plus.
- **Garder les journaux orphelins à part** : sans leur base, ils ne se relisent pas ; SQLite les efface déjà quand Sollicito crée une base.
- **S'arrêter sur un message, ou s'ouvrir vide sans question, quand aucune copie ne peut rendre la base** : le premier interdit Sollicito à qui a perdu ses copies, le second cache la perte.

## Conséquences

- **Positives** : une base disparue ne vide plus aucune sauvegarde ; l'utilisateur l'apprend au lancement, et retrouve ses données d'un clic ; un dossier choisi de nouveau après une réinstallation garde ses copies.
- **Négatives** :
  - la protection s'arrête à la première donnée : après « Ouvrir une base vide », une seule saisie suffit pour que la copie du jour se refasse, et remplace celle du même jour. Celles des autres jours restent, dans la limite de la rotation ;
  - une base sans donnée écrit et efface, chaque heure, une copie provisoire dans son dossier, tant que la copie du jour manque ;
  - si le réglage du dossier ne se lit pas, la question parle d'un dossier choisi, même à qui n'en a jamais choisi, comme dans l'ADR-0024 ;
  - une vieille copie restaurée malgré l'avertissement remplace ensuite celle du même jour, comme dans l'ADR-0024 ;
  - si le dossier par défaut ne se liste pas, ou si le dossier choisi se lit mais ne garde aucune copie de cette installation, et qu'aucune autre copie n'est là, Sollicito s'ouvre vide sans question, comme à une première installation.

## À vérifier

- **Le vrai dialogue de Windows, sur l'exe publié**, à la main, sous un autre compte ou dans une machine virtuelle, jamais sur le dossier d'un utilisateur : il passe au premier plan ; « Restaurer » est le bouton par défaut quand tout s'est lu, « Fermer Sollicito » sinon, dialogue à trois boutons compris ; la croix et Échap le ferment sans rien créer ; chaque bouton fait ce qu'il dit.
- **Une vraie coupure de courant** entre le renommage et le démarrage : les essais tuent le processus, pas la machine.

## Sources

- [ADR-0008](0008-sauvegardes-de-la-base.md) ; [ADR-0012](0012-restauration-d-une-sauvegarde.md) ; [ADR-0024](0024-restauration-au-lancement.md)
- Essais des 2026-12-28 et 2026-12-29, sur le SQLite de `Microsoft.Data.Sqlite` 10.0.15 (3.53.3), gardés dans `BaseVideEtCopiesTests.cs`, `RemplacementDeLaBaseTests.cs`, `DemarrageDeLApiTests.cs` et `base-disparue.test.ts`
