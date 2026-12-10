<?php
/* =====================================================================
 *  competencies.php — moteur d'appariement compétence / niveau
 *  spy.lip6.fr / ServerREST_LIP6/
 * =====================================================================
 *
 *  Portage PHP de UtilityLobby.isCompetencyMatchWithLevel(), jusqu'ici
 *  enfermée dans le client Unity. Externalisée pour que l'éditeur de
 *  scénarios, le jeu et des outils tiers partagent la MÊME implémentation.
 *
 *  Deux classes :
 *
 *    RuleEvaluator      remplace System.Data.DataTable.Compute()
 *    CompetencyMatcher  transliteration des 13 types de contraintes
 *
 * ---------------------------------------------------------------------
 *  POURQUOI PAS eval()
 * ---------------------------------------------------------------------
 *
 *  Le C# évalue la règle avec DataTable.Compute(rule, "") après avoir
 *  substitué chaque label par son compteur. La traduction paresseuse en
 *  PHP serait eval($rule) — et ce serait une exécution de code arbitraire
 *  pilotée par le contenu d'un fichier JSON. Tant que ce fichier reste
 *  sur le serveur le risque est théorique, mais il suffirait qu'un jour
 *  un référentiel soit téléversé, ou que ce code soit réutilisé ailleurs,
 *  pour que la faille devienne réelle. Les règles sont des DONNÉES, pas
 *  du code.
 *
 *  RuleEvaluator est donc un analyseur descendant récursif complet, qui
 *  ne reconnaît que la grammaire ci-dessous et refuse tout le reste.
 *
 * ---------------------------------------------------------------------
 *  DIFFÉRENCES ASSUMÉES AVEC LE C#
 * ---------------------------------------------------------------------
 *
 *  1. Substitution des labels.
 *     Le C# fait rule.Replace(label, count) en séquence. Si un label est
 *     sous-chaîne d'un autre (« ControlInScript » dans
 *     « ConditionalControlInScript »), la première substitution détruit
 *     le second nom et la règle devient incohérente.
 *     Vérifié sur les 4 référentiels actuels : aucune collision. Mais
 *     plutôt que de reproduire le piège, l'évaluateur résout chaque
 *     identifiant au moment de l'analyse lexicale. Le problème ne peut
 *     donc plus se poser, et le résultat est identique partout où le C#
 *     est correct.
 *
 *  2. Erreurs d'évaluation.
 *     En C#, un identifiant inconnu ou une règle mal formée lève une
 *     exception non rattrapée. Ici la compétence est simplement déclarée
 *     non acquise et l'incident est journalisé : un service web ne doit
 *     pas tomber sur une ligne de référentiel mal saisie.
 *
 *  3. Espaces dans le XML.
 *     XmlDocument.PreserveWhitespace vaut false par défaut et supprime
 *     les nœuds de texte purement blancs. DOMDocument les CONSERVE par
 *     défaut : « <script>\n</script> » aurait alors un enfant, et la
 *     contrainte hasChild passerait de false à true. D'où le
 *     preserveWhiteSpace = false posé explicitement avant l'analyse.
 *     C'est la divergence la plus facile à ne pas voir.
 * ===================================================================== */


/* =====================================================================
 *  ÉVALUATEUR DE RÈGLES
 * =====================================================================
 *
 *  Grammaire reconnue, par précédence croissante — celle de
 *  System.Data.DataColumn.Expression, dont Compute() est l'évaluateur :
 *
 *    expr    := orExpr
 *    orExpr  := andExpr ( 'or' andExpr )*
 *    andExpr := notExpr ( 'and' notExpr )*
 *    notExpr := 'not' notExpr | cmpExpr
 *    cmpExpr := addExpr ( ( '=' | '<>' | '<=' | '>=' | '<' | '>' ) addExpr )?
 *    addExpr := mulExpr ( ( '+' | '-' ) mulExpr )*
 *    mulExpr := unary  ( ( '*' | '/' | '%' ) unary )*
 *    unary   := ( '+' | '-' ) unary | primary
 *    primary := nombre | identifiant | '(' expr ')'
 *
 *  Les mots-clés and / or / not sont insensibles à la casse, comme dans
 *  DataTable. Les règles livrées les écrivent en minuscules.
 *
 *  Un identifiant est un label de filtre ; sa valeur est le compteur
 *  calculé par CompetencyMatcher.
 */
final class RuleEvaluator
{
	/** @var array<int,array{0:string,1:mixed}> liste de jetons [type, valeur] */
	private array $tokens = [];
	private int $pos = 0;
	/** @var array<string,int> label => compteur */
	private array $vars = [];

	/**
	 * Évalue une règle et renvoie son résultat booléen.
	 *
	 * @param array<string,int> $vars compteurs par label de filtre
	 * @throws RuntimeException règle mal formée, identifiant inconnu,
	 *                          ou résultat non booléen
	 */
	public function evaluate(string $rule, array $vars): bool
	{
		$this->vars   = $vars;
		$this->tokens = $this->tokenize($rule);
		$this->pos    = 0;

		$value = $this->parseOr();

		if ($this->peek() !== null){
			throw new RuntimeException('jeton inattendu en fin de règle : ' . $this->describe($this->peek()));
		}
		// DataTable.Compute renvoie un object, que le C# force en bool.
		// Une règle qui s'évalue en nombre y lèverait InvalidCastException.
		if (!is_bool($value)){
			throw new RuntimeException('la règle ne produit pas un booléen');
		}
		return $value;
	}

	// -----------------------------------------------------------------
	//  Analyse lexicale
	// -----------------------------------------------------------------

	/** @return array<int,array{0:string,1:mixed}> */
	private function tokenize(string $rule): array
	{
		$tokens = [];
		$len = strlen($rule);
		$i = 0;

		while ($i < $len){
			$c = $rule[$i];

			// Espaces
			if ($c === ' ' || $c === "\t" || $c === "\n" || $c === "\r"){
				$i++;
				continue;
			}

			// Opérateurs à deux caractères, testés AVANT ceux à un seul
			// (sinon « >= » serait lu comme « > » suivi de « = »)
			if ($i + 1 < $len){
				$two = substr($rule, $i, 2);
				if ($two === '<=' || $two === '>=' || $two === '<>'){
					$tokens[] = ['op', $two];
					$i += 2;
					continue;
				}
			}

			if (str_contains('=<>+-*/%()', $c)){
				$tokens[] = ['op', $c];
				$i++;
				continue;
			}

			// Nombre. Le point décimal est accepté : DataTable sait
			// évaluer 1.5, même si aucune règle actuelle n'en contient.
			if (ctype_digit($c)){
				$start = $i;
				while ($i < $len && ctype_digit($rule[$i])) $i++;
				if ($i < $len && $rule[$i] === '.'){
					$i++;
					while ($i < $len && ctype_digit($rule[$i])) $i++;
					$tokens[] = ['num', (float) substr($rule, $start, $i - $start)];
				} else {
					$tokens[] = ['num', (int) substr($rule, $start, $i - $start)];
				}
				continue;
			}

			// Identifiant ou mot-clé
			if (ctype_alpha($c) || $c === '_'){
				$start = $i;
				while ($i < $len && (ctype_alnum($rule[$i]) || $rule[$i] === '_')) $i++;
				$word = substr($rule, $start, $i - $start);
				$lower = strtolower($word);
				if ($lower === 'and' || $lower === 'or' || $lower === 'not'){
					$tokens[] = ['kw', $lower];
				} else {
					$tokens[] = ['id', $word];
				}
				continue;
			}

			throw new RuntimeException('caractère interdit dans la règle : ' . $c);
		}

		return $tokens;
	}

	// -----------------------------------------------------------------
	//  Analyse syntaxique
	// -----------------------------------------------------------------

	/** @return array{0:string,1:mixed}|null */
	private function peek(): ?array
	{
		return $this->tokens[$this->pos] ?? null;
	}

	/** Consomme le jeton courant s'il correspond au type et à la valeur donnés. */
	private function accept(string $type, string $value): bool
	{
		$t = $this->peek();
		if ($t !== null && $t[0] === $type && $t[1] === $value){
			$this->pos++;
			return true;
		}
		return false;
	}

	private function describe(?array $token): string
	{
		return $token === null ? 'fin de règle' : (string) $token[1];
	}

	private function parseOr()
	{
		$left = $this->parseAnd();
		while ($this->accept('kw', 'or')){
			$right = $this->parseAnd();
			$left = $this->toBool($left, 'or') || $this->toBool($right, 'or');
		}
		return $left;
	}

	private function parseAnd()
	{
		$left = $this->parseNot();
		while ($this->accept('kw', 'and')){
			$right = $this->parseNot();
			// Pas de court-circuit : les deux côtés doivent être validés,
			// comme le ferait DataTable qui évalue l'arbre entier.
			$left = $this->toBool($left, 'and') && $this->toBool($right, 'and');
		}
		return $left;
	}

	private function parseNot()
	{
		if ($this->accept('kw', 'not')){
			return !$this->toBool($this->parseNot(), 'not');
		}
		return $this->parseComparison();
	}

	private function parseComparison()
	{
		$left = $this->parseAdditive();

		foreach (['=', '<>', '<=', '>=', '<', '>'] as $op){
			if ($this->accept('op', $op)){
				$right = $this->parseAdditive();
				$a = $this->toNumber($left, $op);
				$b = $this->toNumber($right, $op);
				return match ($op) {
					'='  => $a == $b,
					'<>' => $a != $b,
					'<'  => $a <  $b,
					'>'  => $a >  $b,
					'<=' => $a <= $b,
					'>=' => $a >= $b,
				};
			}
		}
		return $left;
	}

	private function parseAdditive()
	{
		$left = $this->parseMultiplicative();
		while (true){
			if ($this->accept('op', '+')){
				$left = $this->toNumber($left, '+') + $this->toNumber($this->parseMultiplicative(), '+');
			} else if ($this->accept('op', '-')){
				$left = $this->toNumber($left, '-') - $this->toNumber($this->parseMultiplicative(), '-');
			} else {
				return $left;
			}
		}
	}

	private function parseMultiplicative()
	{
		$left = $this->parseUnary();
		while (true){
			if ($this->accept('op', '*')){
				$left = $this->toNumber($left, '*') * $this->toNumber($this->parseUnary(), '*');
			} else if ($this->accept('op', '/')){
				$a = $this->toNumber($left, '/');
				$b = $this->toNumber($this->parseUnary(), '/');
				if ($b == 0) throw new RuntimeException('division par zéro');
				// DataTable fait une division ENTIÈRE quand les deux
				// opérandes sont entiers : 7/2 y vaut 3, pas 3.5.
				$left = (is_int($a) && is_int($b)) ? intdiv($a, $b) : $a / $b;
			} else if ($this->accept('op', '%')){
				$a = $this->toNumber($left, '%');
				$b = $this->toNumber($this->parseUnary(), '%');
				if ($b == 0) throw new RuntimeException('modulo par zéro');
				$left = $a % $b;
			} else {
				return $left;
			}
		}
	}

	private function parseUnary()
	{
		if ($this->accept('op', '-')) return -$this->toNumber($this->parseUnary(), '-');
		if ($this->accept('op', '+')) return  $this->toNumber($this->parseUnary(), '+');
		return $this->parsePrimary();
	}

	private function parsePrimary()
	{
		$t = $this->peek();
		if ($t === null) throw new RuntimeException('règle incomplète');

		if ($t[0] === 'num'){
			$this->pos++;
			return $t[1];
		}

		if ($t[0] === 'id'){
			$this->pos++;
			$name = (string) $t[1];
			// Un identifiant absent signifie que la règle cite un label
			// qui n'est défini par aucun filtre de la compétence.
			if (!array_key_exists($name, $this->vars)){
				throw new RuntimeException('label inconnu dans la règle : ' . $name);
			}
			return $this->vars[$name];
		}

		if ($this->accept('op', '(')){
			$value = $this->parseOr();
			if (!$this->accept('op', ')')) throw new RuntimeException('parenthèse fermante manquante');
			return $value;
		}

		throw new RuntimeException('jeton inattendu : ' . $this->describe($t));
	}

	// -----------------------------------------------------------------

	private function toBool($value, string $op): bool
	{
		if (!is_bool($value)) throw new RuntimeException("opérande non booléenne pour « $op »");
		return $value;
	}

	private function toNumber($value, string $op)
	{
		if (!is_int($value) && !is_float($value)) throw new RuntimeException("opérande non numérique pour « $op »");
		return $value;
	}
}


/* =====================================================================
 *  MOTEUR D'APPARIEMENT
 * ===================================================================== */
final class CompetencyMatcher
{
	/** Sentinelle : « utiliser la longueur de la liste de balises ». Valeur du C#. */
	private const USE_TAG_COUNT = -2;

	private string $referentialPath;
	/** @var array<int,array<string,mixed>>|null cache du JSON décodé */
	private ?array $referentials = null;

	public function __construct(string $referentialPath)
	{
		$this->referentialPath = $referentialPath;
	}

	// -----------------------------------------------------------------
	//  Référentiels
	// -----------------------------------------------------------------

	/**
	 * Charge et met en cache competenciesReferential.json.
	 * @return array<int,array<string,mixed>>
	 * @throws RuntimeException fichier absent ou JSON invalide
	 */
	private function load(): array
	{
		if ($this->referentials !== null) return $this->referentials;

		$raw = @file_get_contents($this->referentialPath);
		if ($raw === false){
			throw new RuntimeException('référentiel illisible : ' . $this->referentialPath);
		}
		$data = json_decode($raw, true);
		if (!is_array($data) || !isset($data['referentials']) || !is_array($data['referentials'])){
			throw new RuntimeException('référentiel mal formé');
		}
		$this->referentials = $data['referentials'];
		return $this->referentials;
	}

	/**
	 * Noms et tailles des référentiels disponibles.
	 * @return array<int,array{name:string,id:int,count:int}>
	 */
	public function listReferentials(): array
	{
		$out = [];
		foreach ($this->load() as $id => $ref){
			$out[] = [
				'name'  => (string) ($ref['name'] ?? ''),
				'id'    => $id,
				'count' => is_array($ref['list'] ?? null) ? count($ref['list']) : 0,
			];
		}
		return $out;
	}

	/**
	 * Référentiel par nom. Recherche sensible à la casse d'abord, puis
	 * insensible : les noms contiennent des espaces et des parenthèses
	 * (« CRCN (Pix) »), autant être tolérant sur la casse.
	 *
	 * @return array<string,mixed>|null
	 */
	private function findReferential(string $name): ?array
	{
		$list = $this->load();
		foreach ($list as $ref){
			if ((string) ($ref['name'] ?? '') === $name) return $ref;
		}
		foreach ($list as $ref){
			if (strcasecmp((string) ($ref['name'] ?? ''), $name) === 0) return $ref;
		}
		return null;
	}

	// -----------------------------------------------------------------
	//  Point d'entrée
	// -----------------------------------------------------------------

	/**
	 * Confronte un niveau aux compétences d'un référentiel et renvoie
	 * celles qui correspondent.
	 *
	 * @param string      $xml  code XML du niveau
	 * @param string      $name nom du référentiel
	 * @param string|null $lang code de langue pour extraire la description
	 *                          localisée ; null => description brute
	 * @return array<string,mixed>
	 * @throws RuntimeException XML invalide ou référentiel introuvable
	 */
	public function evaluateLevel(string $xml, string $name, ?string $lang = null): array
	{
		$referential = $this->findReferential($name);
		if ($referential === null){
			throw new RuntimeException('référentiel inconnu : ' . $name);
		}

		$doc   = $this->parseLevel($xml);
		$xpath = new DOMXPath($doc);

		$matched = [];
		foreach (($referential['list'] ?? []) as $comp){
			if (!is_array($comp)) continue;

			try {
				if (!$this->isCompetencyMatchWithLevel($comp, $doc, $xpath)) continue;
			} catch (RuntimeException $e) {
				// Règle inévaluable : la compétence n'est pas retenue et
				// l'incident est journalisé. Une seule ligne de référentiel
				// mal saisie ne doit pas faire échouer toute la requête.
				error_log(sprintf(
					'API SPY (compétences) : %s / %s : %s',
					$name, (string) ($comp['key'] ?? '?'), $e->getMessage()
				));
				continue;
			}

			// « id » et « description » sont tous deux des chaînes
			// multilingues « [fr]…[/fr][en]…[/en] ». Le C# n'extrait la
			// locale de « id » qu'au moment de l'affichage
			// (ParamCompetenceSystem.cs:664) ; ici les deux sont traités
			// de la même façon, pour que l'appelant n'ait pas à
			// réimplémenter extractLocale().
			$matched[] = [
				'key'         => (string) ($comp['key'] ?? ''),
				'id'          => $this->extractLocale((string) ($comp['name'] ?? ''), $lang),
				'parentKey'   => (string) ($comp['parentKey'] ?? ''),
				'description' => $this->extractLocale((string) ($comp['description'] ?? ''), $lang),
			];
		}

		return [
			'referential'  => (string) ($referential['name'] ?? $name),
			'competencies' => $matched,
		];
	}

	/**
	 * Analyse le XML du niveau.
	 *
	 * Le XML vient de l'appelant, donc de l'extérieur :
	 *  - le chargeur d'entités externes est neutralisé (XXE) ;
	 *  - LIBXML_NOENT n'est PAS passé, donc aucune entité n'est
	 *    substituée et l'expansion exponentielle (« billion laughs »)
	 *    n'a pas lieu ;
	 *  - LIBXML_NONET interdit tout accès réseau pendant l'analyse ;
	 *  - preserveWhiteSpace = false reproduit le comportement par défaut
	 *    de XmlDocument côté C# (voir l'en-tête du fichier).
	 */
	private function parseLevel(string $xml): DOMDocument
	{
		if (function_exists('libxml_set_external_entity_loader')){
			libxml_set_external_entity_loader(static fn() => null);
		}

		$previous = libxml_use_internal_errors(true);
		libxml_clear_errors();

		$doc = new DOMDocument();
		$doc->preserveWhiteSpace = false;
		$ok = $doc->loadXML($xml, LIBXML_NONET);

		$errors = libxml_get_errors();
		libxml_clear_errors();
		libxml_use_internal_errors($previous);

		if ($ok === false){
			$first = $errors[0]->message ?? 'erreur inconnue';
			throw new RuntimeException('XML invalide : ' . trim($first));
		}

		$this->stripBlankTextNodes($doc);
		return $doc;
	}

	/**
	 * Supprime tous les nœuds de texte entièrement blancs.
	 *
	 * POURQUOI CE N'EST PAS REDONDANT AVEC preserveWhiteSpace = false.
	 *
	 * libxml n'élimine un nœud blanc que lorsqu'il le juge « ignorable »,
	 * c'est-à-dire lorsqu'il est entouré d'éléments. Quand le blanc est le
	 * SEUL enfant, libxml le conserve, faute de pouvoir décider s'il s'agit
	 * de contenu textuel significatif :
	 *
	 *     <script outputLine="Dest" type="3">
	 *     </script>
	 *
	 * garde en PHP un enfant #text valant "\n\t". XmlDocument, lui, écarte
	 * tout nœud blanc sans condition dès que PreserveWhitespace vaut false.
	 *
	 * Conséquence directe : la contrainte hasChild considérait ce script
	 * comme rempli. Les compétences PIAF C2.3 et C2.4, qui reposent sur
	 * « PlayerScriptContainsBlocks = 0 », passaient alors de acquise à non
	 * acquise sur 48 des 109 niveaux du dépôt. Divergence silencieuse,
	 * détectée uniquement par comparaison avec une seconde implémentation.
	 *
	 * Les sections CDATA sont préservées : le C# les traite comme du
	 * contenu significatif, pas comme de l'espacement.
	 */
	private function stripBlankTextNodes(DOMDocument $doc): void
	{
		$xpath = new DOMXPath($doc);
		$blanks = $xpath->query('//text()[normalize-space(.) = ""]');
		if ($blanks === false) return;

		// La liste est figée dans un tableau avant suppression : retirer
		// un nœud pendant l'itération d'une DOMNodeList vivante ferait
		// sauter des éléments.
		$toRemove = [];
		foreach ($blanks as $node){
			if ($node instanceof DOMCdataSection) continue;
			$toRemove[] = $node;
		}
		foreach ($toRemove as $node){
			$node->parentNode?->removeChild($node);
		}
	}

	/**
	 * Reproduit Utility.extractLocale() : les descriptions sont de la
	 * forme « [fr]…[/fr][en]…[/en] ». Sans langue demandée, ou si la
	 * langue n'est pas présente, la chaîne est renvoyée telle quelle.
	 */
	private function extractLocale(string $content, ?string $lang): string
	{
		if ($lang === null || $lang === '') return $content;

		$open  = '[' . $lang . ']';
		$close = '[/' . $lang . ']';
		$start = strpos($content, $open);
		$end   = strpos($content, $close);
		if ($start === false || $end === false) return $content;

		$start += strlen($open);
		if ($end < $start) return $content;
		return substr($content, $start, $end - $start);
	}

	// =================================================================
	//  TRANSLITTÉRATION DE UtilityLobby.isCompetencyMatchWithLevel()
	// =================================================================

	/**
	 * @param array<string,mixed> $competency
	 * @throws RuntimeException règle inévaluable
	 */
	private function isCompetencyMatchWithLevel(array $competency, DOMDocument $level, DOMXPath $xpath): bool
	{
		// filtersState : label => ['tags' => DOMElement[], 'count' => int]
		//
		// 'count' vaut USE_TAG_COUNT tant qu'aucune contrainte sum ou
		// countChilds n'a imposé son propre mode de comptage.
		//
		// ATTENTION — en C#, filtersState[label].Item1 est une référence
		// sur une List<XmlNode> que les filtres successifs portant le même
		// label rétrécissent tour à tour. En PHP les tableaux sont copiés
		// à l'affectation : la liste modifiée DOIT être réécrite dans
		// $filtersState à la fin de chaque filtre, sinon les filtres
		// suivants repartiraient de la liste d'origine.
		$filtersState = [];

		foreach (($competency['filters'] ?? []) as $filter){
			if (!is_array($filter)) continue;
			$label = (string) ($filter['label'] ?? '');

			if (array_key_exists($label, $filtersState)){
				// Un filtre de ce label a déjà tout éliminé : inutile
				// d'examiner celui-ci, le résultat restera vide.
				if (count($filtersState[$label]['tags']) === 0) continue;
			} else {
				// Initialisation : toutes les balises du tag demandé.
				// La liste est figée tout de suite, comme le tagList du C#.
				$tagList = [];
				foreach ($level->getElementsByTagName((string) ($filter['tag'] ?? '')) as $tag){
					$tagList[] = $tag;
				}
				$filtersState[$label] = ['tags' => $tagList, 'count' => self::USE_TAG_COUNT];
			}

			$tags  = $filtersState[$label]['tags'];
			$count = $filtersState[$label]['count'];

			foreach (($filter['constraints'] ?? []) as $constraint){
				if (!is_array($constraint)) continue;
				$this->applyConstraint($constraint, $tags, $count, $xpath);
			}

			$filtersState[$label] = ['tags' => $tags, 'count' => $count];
		}

		// Combinaison des filtres par la règle
		$rule = (string) ($competency['rule'] ?? '');
		if ($rule === '') return false;   // comme le C# : pas de règle, pas d'acquis

		$vars = [];
		foreach ($filtersState as $label => $state){
			$vars[$label] = ($state['count'] === self::USE_TAG_COUNT)
				? count($state['tags'])
				: $state['count'];
		}

		return (new RuleEvaluator())->evaluate($rule, $vars);
	}

	/**
	 * Applique une contrainte : rétrécit $tags, et/ou fixe $count.
	 *
	 * @param array<string,mixed> $constraint
	 * @param array<int,DOMElement> $tags  modifié sur place
	 * @param int                   $count modifié sur place
	 */
	private function applyConstraint(array $constraint, array &$tags, int &$count, DOMXPath $xpath): void
	{
		$type  = (string) ($constraint['constraint'] ?? '');
		$attr  = $constraint['attribute']  ?? null;
		$value = $constraint['value']      ?? null;
		$tag2  = $constraint['tag2']       ?? null;
		$attr2 = $constraint['attribute2'] ?? null;
		$val2  = $constraint['value2']     ?? null;

		switch ($type){

			// L'attribut vaut exactement la valeur donnée
			case '=':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null || $a !== $value) array_splice($tags, $t, 1);
				}
				break;

			// L'attribut ne vaut pas la valeur donnée.
			// Noter que l'attribut ABSENT élimine aussi la balise : le C#
			// teste la nullité en premier. Ce n'est pas la négation de
			// « = », et c'est volontaire.
			case '<>':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null || $a === $value) array_splice($tags, $t, 1);
				}
				break;

			// Comparaisons numériques.
			//
			// Pour l'attribut « limit », -1 signifie « illimité » et doit
			// donc se comporter comme +infini. D'où les clauses
			// supplémentaires reprises telles quelles du C#.
			//
			// Si l'attribut OU la valeur de la contrainte ne sont pas des
			// entiers, le C# lève une exception rattrapée qui élimine la
			// balise. parseIntStrict() renvoie null dans ces cas-là.
			case '>':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					$lv = $this->parseIntStrict($a);
					$cv = $this->parseIntStrict($value);
					if ($lv === null || $cv === null){ array_splice($tags, $t, 1); continue; }
					if ($lv <= $cv && ($attr !== 'limit' || $lv !== -1)) array_splice($tags, $t, 1);
				}
				break;

			case '<':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					$lv = $this->parseIntStrict($a);
					$cv = $this->parseIntStrict($value);
					if ($lv === null || $cv === null){ array_splice($tags, $t, 1); continue; }
					if ($lv >= $cv || ($attr === 'limit' && $lv === -1)) array_splice($tags, $t, 1);
				}
				break;

			case '>=':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					$lv = $this->parseIntStrict($a);
					$cv = $this->parseIntStrict($value);
					if ($lv === null || $cv === null){ array_splice($tags, $t, 1); continue; }
					if ($lv < $cv && ($attr !== 'limit' || $lv !== -1)) array_splice($tags, $t, 1);
				}
				break;

			case '<=':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					$lv = $this->parseIntStrict($a);
					$cv = $this->parseIntStrict($value);
					if ($lv === null || $cv === null){ array_splice($tags, $t, 1); continue; }
					if ($lv > $cv || ($attr === 'limit' && $lv === -1)) array_splice($tags, $t, 1);
				}
				break;

			// La valeur de l'attribut est une SOUS-CHAÎNE de la valeur de
			// la contrainte, qui sert de liste : « Forward|TurnLeft|… ».
			// C'est bien un test de sous-chaîne et non d'appartenance
			// exacte : « Turn » serait accepté. Comportement d'origine.
			case 'isIncludedIn':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null || !str_contains((string) $value, $a)) array_splice($tags, $t, 1);
				}
				break;

			// Il existe AILLEURS dans le document une balise tag2 dont
			// l'attribut attribute2 porte la même valeur.
			case 'sameValue':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					if (!$this->hasTwinNode($tags[$t], (string) $tag2, $attr2, $a)) array_splice($tags, $t, 1);
				}
				break;

			// L'inverse : aucune autre balise ne porte la même valeur.
			case 'differentFrom':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					if ($this->hasTwinNode($tags[$t], (string) $tag2, $attr2, $a)) array_splice($tags, $t, 1);
				}
				break;

			// La balise a au moins un enfant.
			// Dépend du preserveWhiteSpace = false posé dans parseLevel().
			case 'hasChild':
				for ($t = count($tags) - 1; $t >= 0; $t--){
					if (!$tags[$t]->hasChildNodes()) array_splice($tags, $t, 1);
				}
				break;

			// Change la règle de comptage : au lieu de compter les balises
			// restantes, on SOMME la valeur de l'attribut sur ces balises.
			// Un « limit » à -1 (illimité) compte pour 999.
			case 'sum':
				$sum = 0;
				for ($t = count($tags) - 1; $t >= 0; $t--){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){ array_splice($tags, $t, 1); continue; }
					$lv = $this->parseIntStrict($a);
					if ($lv === null){ array_splice($tags, $t, 1); continue; }
					if ($lv === -1) $lv = 999;
					$sum += $lv;
				}
				$count = $sum;
				break;

			// Change la règle de comptage : on compte les DESCENDANTS des
			// balises restantes correspondant au critère (tag2, attribute2,
			// value2). tag2 peut lister plusieurs noms séparés par « | ».
			//
			// Aucune balise n'est éliminée ici : seul le compteur change.
			case 'countChilds':
				$found = 0;
				$names = explode('|', (string) $tag2);
				foreach ($tags as $tag){
					foreach ($names as $tagName){
						if ($tagName === '') continue;
						// Le nom vient du référentiel, donc du serveur, mais
						// il part dans une expression XPath : on vérifie
						// qu'il ne contient qu'un nom d'élément.
						if (preg_match('/^[A-Za-z_][A-Za-z0-9_.\-]*$/', $tagName) !== 1) continue;

						$targets = $xpath->query('.//' . $tagName, $tag);
						if ($targets === false) continue;

						if ($attr2 === null){
							// Pas d'attribut ciblé : on compte les balises
							$found += $targets->length;
						} else {
							foreach ($targets as $target){
								$v = $this->attr($target, $attr2);
								if ($v === null) continue;
								// Pas de valeur ciblée : la présence de
								// l'attribut suffit
								if ($val2 === null) $found++;
								else if ($v === $val2) $found++;
							}
						}
					}
				}
				$count = $found;
				break;

			// Ne conserve qu'un exemplaire de chaque valeur apparaissant
			// PLUSIEURS fois. Les valeurs uniques sont éliminées, ainsi
			// que les balises sans l'attribut. Le compteur final est donc
			// le nombre de valeurs dupliquées.
			case 'countDuplicateOnce':
				for ($t = 0; $t < count($tags); $t++){
					$a = $this->attr($tags[$t], $attr);
					if ($a === null){
						array_splice($tags, $t, 1);
						$t--;
						continue;
					}
					$duplicated = false;
					for ($t2 = $t + 1; $t2 < count($tags); $t2++){
						$b = $this->attr($tags[$t2], $attr);
						if ($b !== null && $b === $a){
							$duplicated = true;
							array_splice($tags, $t2, 1);
							$t2--;
						}
					}
					if (!$duplicated){
						array_splice($tags, $t, 1);
						$t--;
					}
				}
				break;

			// Contrainte inconnue : le switch C# n'a pas de default, la
			// contrainte est donc ignorée sans effet. Même comportement.
			default:
				break;
		}
	}

	// -----------------------------------------------------------------
	//  Utilitaires
	// -----------------------------------------------------------------

	/**
	 * Valeur d'un attribut, ou null s'il est absent.
	 *
	 * getAttribute() renvoie '' aussi bien pour un attribut absent que
	 * pour un attribut vide : il faut passer par hasAttribute() pour
	 * distinguer les deux, comme le fait GetNamedItem() en C#.
	 */
	private function attr(DOMNode $node, $name): ?string
	{
		if (!is_string($name) || $name === '') return null;
		if (!($node instanceof DOMElement)) return null;
		return $node->hasAttribute($name) ? $node->getAttribute($name) : null;
	}

	/**
	 * Existe-t-il, ailleurs dans le document, une balise $tag2 dont
	 * l'attribut $attr2 vaut $value ? La balise elle-même est exclue.
	 */
	private function hasTwinNode(DOMNode $self, string $tag2, $attr2, string $value): bool
	{
		$doc = $self->ownerDocument;
		if ($doc === null || $tag2 === '') return false;

		foreach ($doc->getElementsByTagName($tag2) as $node){
			// isSameNode() plutôt que === : rien ne garantit que deux
			// accès au même nœud libxml rendent la même instance PHP.
			if ($node->isSameNode($self)) continue;
			$v = $this->attr($node, $attr2);
			if ($v !== null && $v === $value) return true;
		}
		return false;
	}

	/**
	 * Équivalent de int.Parse() : renvoie null là où le C# lèverait une
	 * exception. Accepte les espaces de bordure et un signe, rien d'autre
	 * — notamment pas « 3.5 », pas « 1e3 », pas la chaîne vide.
	 */
	private function parseIntStrict($value): ?int
	{
		if (!is_string($value) && !is_int($value)) return null;
		if (is_int($value)) return $value;
		if (preg_match('/^\s*[+-]?[0-9]+\s*$/', $value) !== 1) return null;
		return (int) trim($value);
	}
}
