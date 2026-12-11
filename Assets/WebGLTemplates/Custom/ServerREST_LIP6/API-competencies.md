# Service d'analyse de compétences — API SPY

Externalisation de `UtilityLobby.isCompetencyMatchWithLevel()`, jusqu'ici
enfermée dans le client Unity. Le jeu, l'éditeur de scénarios et des outils
tiers partagent désormais une seule implémentation, qui ne peut plus diverger
d'une version du client à l'autre.

| Fichier | Rôle |
|---|---|
| `competencies.php` | moteur : `CompetencyMatcher` + `RuleEvaluator` |
| `index_new_v2.php` | routage des deux points d'entrée |

Déposer `competencies.php` à côté de `index_new_v2.php` et de `rest.php`.
Aucune base de données n'est sollicitée.

---

## Points d'entrée

### `GET ?referentialList`

```bash
curl 'https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php?referentialList'
```

```json
{"referentials":[
  {"name":"SPY","id":0,"count":47},
  {"name":"PIAF","id":1,"count":32},
  {"name":"CRCN (Pix)","id":2,"count":7},
  {"name":"Harmony","id":3,"count":12}
]}
```

### `POST ?competencies`

`Content-Type: application/json`

```json
{
  "referential": "PIAF",
  "level": "<level>…</level>",
  "lang": "fr"
}
```

| Champ | Obligatoire | Description |
|---|---|---|
| `referential` | oui | nom du référentiel, casse indifférente |
| `level` | oui | XML du niveau, 2 Mio maximum |
| `lang` | non | extrait la description localisée (`[fr]…[/fr]`). Absent : description brute |

Réponse : **les compétences du référentiel qui correspondent au niveau**, et
rien d'autre.

```json
{
  "referential": "PIAF",
  "competencies": [
    {
      "key": "C1.1",
      "id": "C1.1 Nommer des objets et séquence d'actions",
      "parentKey": "C1",
      "description": "Être capable de donner des noms à des objets…"
    },
    {
      "key": "C2.1",
      "id": "C2.1 Ordonner une séquence d'actions pour atteindre un objectif",
      "parentKey": "C2",
      "description": "Étant donné une liste non ordonnée d'actions…"
    }
  ]
}
```

Une compétence dont la règle est inévaluable est écartée, et l'incident est
journalisé. Une seule ligne de référentiel mal saisie ne fait pas échouer la
requête entière.

`id` et `description` sont stockés en base sous forme multilingue
(`[fr]…[/fr][en]…[/en]`). Avec `lang`, les deux sont extraits ici, pour que
chaque outil appelant n'ait pas à réimplémenter `Utility.extractLocale()` —
c'est le genre de duplication que l'externalisation du moteur vise justement à
supprimer. Sans `lang`, les deux champs sortent bruts.

### Codes de retour

| Code | Cas |
|---|---|
| 200 | analyse effectuée |
| 400 | corps JSON illisible, ou XML du niveau invalide |
| 404 | référentiel inconnu — la réponse liste les noms acceptés |
| 406 | `Content-Type` inattendu |
| 413 | niveau au-delà de 2 Mio |
| 417 | `level` ou `referential` manquant |
| 500 | `competenciesReferential.json` illisible ou mal formé |

### Exemple

```bash
php -r 'echo json_encode([
  "referential" => "PIAF",
  "level"       => file_get_contents("Niveau01.3.xml"),
  "lang"        => "fr",
]);' > body.json

curl -X POST -H 'Content-Type: application/json' --data-binary @body.json \
  'https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php?competencies'
```

---

## `GET ?competencyIndex` — index précalculé

Les compétences d'une mission livrée avec le jeu sont une propriété **fixe du
fichier** : elles ne dépendent ni du joueur, ni de la partie. Cet index les
calcule une fois et les sert comme un fichier statique, pour que l'écran-titre
et l'éditeur de scénarios n'aient plus rien à calculer ni à demander mission
par mission.

```json
{
  "generated": "2026-12-11T10:00:00+01:00",
  "fingerprint": "322902f9…",
  "levelCount": 109,
  "durationMs": 300,
  "levels": {
    "Levels/Explorateur/Niveau03.xml": {
      "SPY":  ["SPY_Fog", "SPY_StepByStep"],
      "PIAF": ["C2.3", "C2.6"]
    }
  }
}
```

Les clés sont les chemins **relatifs**, tels que `LevelsList.json` et
`ScenarioList.json` désignent les missions — pas l'URL absolue, qui contient la
racine de déploiement et change à chaque version. Le client sait déjà passer de
l'une à l'autre.

Un objet vide signifie « analysée, aucune compétence ». Une mission **absente**
de l'index n'a pas été analysée et relève de `?competencies`.

Taille mesurée sur les 109 missions × 4 référentiels : **31 Ko**, soit environ
2 Ko une fois gzippé — à comparer aux 85 Ko de missions que chaque client
télécharge déjà au démarrage. Vérifier que le serveur gzippe bien
`application/json`, sans quoi c'est 31 Ko.

### Mise à jour, sans tâche de fond

La fraîcheur est vérifiée à l'occasion des requêtes ordinaires de l'API,
quelles qu'elles soient. Trois niveaux, du moins cher au plus cher :

| | Coût | Fréquence |
|---|---|---|
| un `filemtime()` sur l'index | ~0 | **chaque requête** |
| balayage des ~110 fichiers (chemin, taille, date) | ~1 ms | au plus une fois par minute |
| reconstruction complète | ~300 ms | seulement si l'empreinte a changé |

Mesuré : une requête ordinaire avec index à jour prend **1,0 à 1,5 ms** au
total, entretien compris.

Le travail est repoussé **après** l'envoi de la réponse
(`register_shutdown_function` + `fastcgi_finish_request`), donc le joueur
n'attend jamais, même la fois où l'index est reconstruit.

> `fastcgi_finish_request()` n'existe que sous PHP-FPM. Sous mod_php, le client
> attend la reconstruction — ~300 ms, une fois par modification de contenu. Le
> reste du temps le coût est identique : un `stat()`.

**L'empreinte, et pas la date la plus récente.** Restaurer une version
antérieure d'une mission lui rend une date *ancienne* : un maximum de dates ne
bougerait pas et l'index resterait faux. L'empreinte est le SHA-256 de la liste
triée des (chemin, taille, date) de toutes les missions, plus le référentiel —
changer une règle du référentiel invalide donc l'index entier, ce qui est
correct.

**Les missions sont trouvées en balayant le répertoire**, pas en lisant
`LevelsList.json`. Vérifié sur le dépôt : les missions des scénarios sont bien
incluses dans `LevelsList.json`, mais 9 fichiers présents sur le disque ne
figurent dans aucune des deux listes. Le balayage couvre les deux manifestes et
survit à l'ajout d'une mission à un scénario sans mise à jour de l'autre liste.

### Concurrence

En début de cours, 150 clients arrivent en quelques secondes. Trois
précautions : un verrou exclusif (un seul processus reconstruit), une seconde
vérification après obtention du verrou (celui qui attendait trouve le travail
fait), et une écriture atomique par `rename()` (aucun lecteur ne voit un index
à moitié écrit).

Vérifié : 30 requêtes simultanées sur un index absent → 30 réponses 200,
30 JSON valides, une seule empreinte, **une seule reconstruction** au journal.

---

## Configuration

Le chemin du référentiel vaut par défaut
`__DIR__/../StreamingAssets/Competencies/competenciesReferential.json`, soit le
**même fichier que celui embarqué dans le client Unity**. C'est délibéré : un
second exemplaire finirait par diverger. Surchargeable depuis `lib/config.php` :

```php
define('SPY_REFERENTIAL_PATH', '/chemin/vers/competenciesReferential.json');
define('SPY_LEVELS_DIR',       '/chemin/vers/StreamingAssets/Levels');
define('SPY_CACHE_DIR',        __DIR__ . '/../var/spy-cache');
```

Par défaut, les missions sont cherchées dans `../StreamingAssets/Levels` et
l'index est écrit dans `../../../var/spy-cache`, à côté de `var/spy-ratelimit`.
Ce répertoire doit être **hors racine web** — l'index est servi par PHP, il n'a
pas à être joignable directement — et accessible en écriture :

```bash
mkdir -p var/spy-cache && chown www-data: var/spy-cache && chmod 700 var/spy-cache
```

S'il ne l'est pas, `?competencyIndex` répond 503 avec un `Retry-After` et
l'incident est journalisé ; `?competencies` continue de fonctionner.

Plafond de débit dédié : `RATELIMIT_COMP = 2000` par fenêtre de 10 minutes, en
mode observation comme les autres (il journalise, il ne refuse rien).

---

## Ce qui remplace `DataTable.Compute`

Le C# substitue chaque label par son compteur puis confie la chaîne obtenue à
`System.Data.DataTable.Compute()`. La traduction paresseuse en PHP serait
`eval($rule)` — une exécution de code arbitraire pilotée par le contenu d'un
fichier JSON. Tant que ce fichier reste sur le serveur le risque est théorique,
mais il suffirait qu'un référentiel soit un jour téléversé pour qu'il devienne
réel. **Les règles sont des données, pas du code.**

`RuleEvaluator` est donc un analyseur descendant récursif qui ne reconnaît que
la grammaire de `DataColumn.Expression`, par précédence croissante :

```
expr    := orExpr
orExpr  := andExpr ( 'or' andExpr )*
andExpr := notExpr ( 'and' notExpr )*
notExpr := 'not' notExpr | cmpExpr
cmpExpr := addExpr ( ( '=' | '<>' | '<=' | '>=' | '<' | '>' ) addExpr )?
addExpr := mulExpr ( ( '+' | '-' ) mulExpr )*
mulExpr := unary  ( ( '*' | '/' | '%' ) unary )*
unary   := ( '+' | '-' ) unary | primary
primary := nombre | identifiant | '(' expr ')'
```

Tout le reste est refusé. `and` / `or` / `not` sont insensibles à la casse,
comme dans DataTable. La division entre deux entiers est entière (`7/2` vaut
`3`), comme dans DataTable.

Les règles actuelles n'emploient que `= >= > < + - ( ) and or` ; `* / % <> not`
sont implémentés pour que de futurs référentiels ne butent pas dessus.

---

## Divergences assumées avec le C#

**Substitution des labels.** Le C# enchaîne les `rule.Replace(label, count)`.
Si un label est sous-chaîne d'un autre — `ControlInScript` dans
`ConditionalControlInScript` — la première substitution détruit le second nom
et la règle devient incohérente. Vérifié sur les 4 référentiels actuels :
aucune collision. Plutôt que de reproduire le piège, l'évaluateur résout chaque
identifiant à l'analyse lexicale. Le problème ne peut plus se poser, et le
résultat est identique partout où le C# est correct.

**Erreurs d'évaluation.** En C#, un identifiant inconnu ou une règle mal formée
lève une exception non rattrapée. Ici la compétence est déclarée non acquise et
l'incident journalisé.

**Nœuds blancs — la divergence qui ne se voit pas.** `XmlDocument`
(`PreserveWhitespace = false` par défaut) supprime inconditionnellement les
nœuds de texte entièrement blancs. `DOMDocument` les conserve, et
`preserveWhiteSpace = false` **ne suffit pas** : libxml n'élimine un nœud blanc
que lorsqu'il le juge ignorable, c'est-à-dire entouré d'éléments. Quand le
blanc est le seul enfant, il le garde :

```xml
<script outputLine="Dest" editMode="0" type="3">
</script>
```

gardait en PHP un enfant `#text` valant `"\n\t"`. La contrainte `hasChild`
considérait donc ce script comme rempli, et les compétences PIAF **C2.3** et
**C2.4**, qui reposent sur `PlayerScriptContainsBlocks = 0`, basculaient de
acquise à non acquise sur **48 des 109 niveaux du dépôt**.

D'où le balayage explicite `//text()[normalize-space(.) = ""]` après analyse,
dans `stripBlankTextNodes()`. Les sections CDATA sont préservées : le C# les
traite comme du contenu significatif.

---

## Sécurité

Le XML vient de l'appelant, donc de l'extérieur.

| Vecteur | Parade |
|---|---|
| XXE (lecture de fichiers locaux) | `libxml_set_external_entity_loader(fn() => null)` |
| Accès réseau pendant l'analyse | `LIBXML_NONET` |
| Expansion d'entités (*billion laughs*) | `LIBXML_NOENT` **non** passé : aucune entité n'est substituée |
| Saturation mémoire | plafond de 2 Mio sur `level` |
| Injection via la règle | analyseur dédié, pas d'`eval()` |
| Injection XPath via `tag2` | nom d'élément validé par expression régulière avant `query()` |

Vérifié : une charge XXE visant `file:///tmp/secret.txt` renvoie 400
(`Attribute references external entity`) sans aucune fuite, et une charge
*billion laughs* à expansion théorique de 100 Mo se termine en 0,22 s avec un
pic mémoire de 4 Mo.

---

## Vérification

**Contre-portage indépendant.** Une seconde transliteration du C# a été écrite
en Python, depuis la source C# et non depuis le portage PHP, avec un évaluateur
de règles suivant un chemin différent (substitution séquentielle à la manière
du `rule.Replace` d'origine, puis évaluation par l'analyseur de CPython).

Les deux implémentations ont été confrontées sur **les 109 niveaux du dépôt ×
les 98 compétences des 4 référentiels**, soit **10 682 verdicts** :

| Étape | Divergences |
|---|---|
| Première exécution | **48** — compétences PIAF C2.3 et C2.4 |
| Après correction des nœuds blancs | **0** |

C'est cette comparaison, et elle seule, qui a révélé le problème des nœuds
blancs. Relire le code ne l'aurait pas montré : les deux versions semblaient
dire la même chose.

**Évaluateur de règles** : 32 cas, 0 échec — précédences, `not` prioritaire sur
`and`, parenthèses imbriquées, absence d'espaces (`A >=1`), division entière,
collisions de sous-chaînes entre labels, et rejet des entrées hostiles
(`A; DROP TABLE SPY`, `system("ls")`, parenthèses déséquilibrées, label
inconnu, résultat non booléen).

**Point d'entrée** : les 8 codes de retour vérifiés de bout en bout sur un
serveur PHP réel.

**Performance** : 2,7 ms pour confronter un niveau aux 4 référentiels (98
compétences), pic mémoire 2 Mo. Le plus gros niveau du dépôt (10,6 Kio)
s'analyse en 2,0 ms.

---

