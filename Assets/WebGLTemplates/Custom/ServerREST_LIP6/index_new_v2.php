<?php
/* =====================================================================
 *  API SPY — point d'entrée REST
 *  spy.lip6.fr / ServerREST_LIP6 / index_new_v2.php
 * =====================================================================
 *
 *  POST  (corps JSON)          sauvegarde la progression d'un joueur
 *  POST  ?competencies (corps JSON)         à partir du code xml d'une
 *     mission, d'un nom de réréfentiel et d'une langue (optionnel),
 *     renvoie la liste des compétences de cette mission pour ce référentiel
 *  GET   ?idSession=XXXX       relit la progression d'un joueur
 *  GET   ?scenarioList         liste des scénarios publiés
 *  GET   ?referentialList      liste des référentiels disponibles
 *  GET   ?competencyIndex      analyse pré-calculée des compétences de chaque mission
 *  GET   ?file=<url>           proxy de téléchargement (niveaux, images, sons)
 *
 * ---------------------------------------------------------------------
 *  RÉVISION SÉCURITÉ — récapitulatif des changements
 * ---------------------------------------------------------------------
 *
 *  1. ÉCRITURE NON DESTRUCTRICE
 *     REPLACE INTO supprimait puis réinsérait la ligne : un POST tronqué,
 *     vide ou malveillant effaçait toute la progression. Remplacé par un
 *     INSERT ... ON DUPLICATE KEY UPDATE dans une transaction, précédé
 *     d'un SELECT ... FOR UPDATE, avec fusion monotone des compteurs.
 *     Voir la section « FUSION NON DESTRUCTRICE ».
 *
 *  2. LIMITATION DE DÉBIT, EN MODE OBSERVATION
 *     Compteurs par IPv4 entière ou préfixe IPv6 /64. Livrés en mode
 *     observation (RATELIMIT_ENFORCE = false) : ils journalisent sans
 *     rien refuser, pour mesurer l'usage réel avant de décider.
 *
 *  3. PROXY ?file= — XSS CORRIGÉE
 *     Le Content-Type distant était renvoyé tel quel, ce qui permettait
 *     de faire exécuter du HTML tiers sous l'origine spy.lip6.fr. Les
 *     réponses sortent désormais en application/octet-stream.
 *
 *  4. PROXY ?file= — PLAFOND DE TAILLE
 *     Sans limite, une seule URL épuisait la mémoire PHP.
 *
 *  5. PROXY ?file= — IPv4 ET IPv6
 *     gethostbyname() ne résolvait que l'IPv4, rendant tout hôte
 *     IPv6-only injoignable. Résolution par dns_get_record() (A + AAAA),
 *     validation de TOUTES les adresses, épinglage des seules adresses
 *     retenues dans curl.
 *
 *  6. VALIDATION DU CODE DE SESSION
 *     Format contrôlé et normalisé avant toute requête SQL.
 *
 *  7. CORRECTIONS ANNEXES
 *     - urldecode() sur le corps JSON supprimé (corrompait les « %XX »)
 *     - le 417 ne reflète plus l'entrée de l'appelant
 *     - CURLOPT_PROTOCOLS_STR si disponible (l'autre est déprécié)
 *     - identifiants dans l'URL rejetés
 *     - redirections relatives résolues puis revalidées
 * ===================================================================== */

	require_once "rest.php";
	require_once "competencies.php";		// moteur d'appariement compétence / niveau
	require_once "competencyIndex.php";	// index précalculé mission -> compétences
	require __DIR__ . '/../../../lib/bdConnexionAndConfig.php'; # Chargement du fichier bdConnexionAndConfig.php

	class Rest_Api extends Rest_Rest {

		// =============================================================
		//  CONFIGURATION — proxy de téléchargement
		// =============================================================

		private int $timeout = 5;                     // secondes, connexion et transfert
		private int $max_redirects = 5;               // sauts suivis avant abandon
		private int $max_file_size = 20971520;        // 20 Mio
		private int $max_addresses = 8;               // adresses épinglées par hôte

		// =============================================================
		//  CONFIGURATION — limitation de débit
		// =============================================================

		// Répertoire des compteurs. DOIT être hors de la racine web et
		// accessible en écriture par PHP. Surchargeable depuis la
		// configuration : define('SPY_RATELIMIT_DIR', '...')
		private const RATELIMIT_DIR_DEFAULT = __DIR__ . '/../../../var/spy-ratelimit';

		// Compteurs inaccessibles (droits, disque plein) : laisse-t-on passer ?
		//   true  : oui, avec une trace dans les journaux. Une erreur de
		//           configuration ne bloque pas une séance de classe.
		//   false : refus strict.
		private const RATELIMIT_FAIL_OPEN = true;

		// Durée de la fenêtre de comptage, en secondes.
		private const RATELIMIT_WINDOW = 600;         // 10 minutes

		// -------------------------------------------------------------
		//  MODE D'APPLICATION
		// -------------------------------------------------------------
		//
		//   false : on compte et on JOURNALISE ce qui aurait été bloqué,
		//           sans rien refuser. Les compteurs sont alors un
		//           DÉTECTEUR, pas une barrière.
		//   true  : on refuse avec un 429.
		//
		// Livré à false, et c'est délibéré. Ce ne sont pas ces plafonds
		// qui protègent les comptes, c'est l'entropie des codes de
		// session. Sans AUCUNE limitation, pour 100 000 joueurs dans un
		// espace de 32^10 ≈ 1,13 × 10^15 codes, il faut 11,3 milliards de
		// tirages pour tomber sur un code valide — soit 130 jours à
		// 1 000 requêtes par seconde en continu, ce qui serait un déni de
		// service visible et non une attaque discrète.
		//
		// Ajouté à cela la fusion monotone, qui rend l'écriture non
		// destructrice, il ne reste au plafond qu'un rôle anti-inondation.
		// Mis en balance avec le coût d'un faux positif — une séance
		// interrompue devant 150 élèves —, mieux vaut mesurer d'abord.
		private const RATELIMIT_ENFORCE = false;

		// -------------------------------------------------------------
		//  PLAFONDS, par client et par fenêtre
		// -------------------------------------------------------------
		//
		// Un « client » est une IPv4 entière ou un préfixe IPv6 /64, donc
		// en pratique un ÉTABLISSEMENT ENTIER derrière son NAT.
		//
		// Dimensionnés pour un collège faisant jouer 5 classes en
		// parallèle, soit ~150 joueurs simultanés, avec un facteur 3 à 5
		// de marge :
		//
		//   post  : 150 × (3 fins de niveau + réglages)  ≈ 900   -> 5000
		//   fetch : 150 × 5 fichiers externes            ≈ 750   -> 3000
		//   get   : ~150 démarrages de session                   -> 3000
		//   miss  : 150 créations = 150 échecs LÉGITIMES         -> 1000
		//
		// ATTENTION au compteur « miss » : chaque création de session
		// produit un échec légitime, puisque le client vérifie que son
		// code est libre. Un plafond serré se déclencherait avant même
		// que quiconque ait joué. C'est l'erreur de dimensionnement la
		// plus facile à commettre ici.
		private const RATELIMIT_GET      = 3000;      // lectures de progression
		private const RATELIMIT_GET_MISS = 1000;      // lectures d'un code INEXISTANT
		private const RATELIMIT_POST     = 5000;      // sauvegardes
		private const RATELIMIT_FETCH    = 3000;      // proxy ?file=
		private const RATELIMIT_COMP     = 2000;      // analyse de compétences

		// =============================================================
		//  CONFIGURATION — service d'analyse de compétences
		// =============================================================

		// Référentiel de compétences. Même fichier que celui embarqué dans
		// le client Unity (StreamingAssets/Competencies/), pour que le jeu
		// et le service web ne puissent pas diverger.
		// Surchargeable : define('SPY_REFERENTIAL_PATH', '...')
		private const REFERENTIAL_PATH_DEFAULT = __DIR__ . '/../StreamingAssets/Competencies/competenciesReferential.json';

		// Taille maximale du XML d'un niveau. Les niveaux du jeu font
		// quelques dizaines de kilo-octets ; 2 Mio laisse une marge large
		// tout en empêchant qu'un envoi démesuré sature la mémoire PHP.
		private const MAX_LEVEL_SIZE = 2097152;       // 2 Mio

		// Racine des missions livrées avec le jeu, balayée pour construire
		// l'index. Surchargeable : define('SPY_LEVELS_DIR', '...')
		private const LEVELS_DIR_DEFAULT = __DIR__ . '/../StreamingAssets/Levels';

		// Emplacement de l'index calculé. Hors racine web : il est servi
		// par PHP, il n'a pas à être joignable directement.
		// Surchargeable : define('SPY_CACHE_DIR', '...')
		private const CACHE_DIR_DEFAULT = __DIR__ . '/../../../var/spy-cache';

		// =============================================================
		//  CONFIGURATION — format des codes de session
		// =============================================================

		// Couvre les deux formats en circulation :
		//   - ancien : hexadécimal, 1 à 8 caractères (String.Format "{0:X}")
		//   - nouveau : base32 Crockford, 10 caractères (SessionCode.cs)
		// Aucune migration de base n'est donc nécessaire.
		private const SESSION_ID_PATTERN = '/^[0-9A-Z]{1,16}$/';

		private string $lastContentType = 'application/octet-stream';

		public function __construct(){
			parent::__construct();				// Init parent contructor
		}

		// =============================================================
		//  NORMALISATION DES ENTRÉES
		// =============================================================

		/**
		 * Encode un dictionnaire pour Unity : un tableau vide doit donner {}
		 * et non [].
		 * (PHP 8 : count() sur une valeur non tableau lève une TypeError)
		 */
		private function encodeDict($value): string {
			if (is_array($value)){
				return count($value) === 0 ? "{}" : json_encode($value);
			}
			if (is_string($value) && $value !== ''){
				return $value; // déjà encodé côté client
			}
			return "{}";
		}

		/**
		 * PDO convertit false en '' : refusé par MySQL en mode strict pour
		 * une colonne entière.
		 */
		private function normalizeScalar($value){
			if (is_bool($value)){
				return $value ? 1 : 0;
			}
			return $value;
		}

		/**
		 * Normalise et valide un code de session : majuscules, espaces et
		 * tirets retirés, format contrôlé.
		 *
		 * Renvoie le code normalisé, ou null s'il est mal formé. Aucune
		 * requête SQL n'est émise avec une valeur non validée.
		 */
		private function normalizeSessionId($value): ?string {
			if (!is_string($value)) return null;
			$id = strtoupper(preg_replace('/[\s-]+/', '', $value));
			return preg_match(self::SESSION_ID_PATTERN, $id) === 1 ? $id : null;
		}

		// =============================================================
		//  FUSION NON DESTRUCTRICE
		// =============================================================
		//
		// On ne peut pas authentifier l'auteur d'un POST : le client WebGL
		// s'exécute sur la machine du joueur, donc tout secret qu'il
		// porterait est extractible du .wasm, et toute requête qu'il émet
		// est rejouable (« Copier comme cURL » dans les outils de
		// développement suffit). C'est le problème du client non fiable,
		// et il n'a pas de solution.
		//
		// On rend donc l'écriture INOFFENSIVE plutôt que d'essayer d'en
		// contrôler l'origine. Les deux champs qui comptent s'y prêtent :
		//
		//   Dictionary<string,int> progression  // niveaux débloqués par scénario
		//   Dictionary<string,int> highScore    // étoiles par niveau
		//
		// Ces valeurs ne peuvent que croître. Le serveur garde donc le
		// maximum, et conserve les clés absentes de la requête. Un POST
		// avec "progression":{} ne détruit plus rien : il ne fait rien.
		//
		// Vérifié dans le jeu : il n'existe aucune remise à zéro de compte,
		// donc cette fusion ne bloque aucune fonctionnalité existante. Si
		// une telle fonction est ajoutée un jour, il lui faudra un chemin
		// explicite — sinon elle semblera ne rien faire, sans message.

		/**
		 * Fusion monotone de deux dictionnaires clé => entier.
		 *
		 * - une valeur ne peut que croître ;
		 * - les clés absentes de l'entrant sont conservées ;
		 * - les valeurs non numériques de l'entrant sont ignorées ;
		 * - un corps JSON invalide laisse l'existant intact.
		 */
		private function mergeMonotonic(?string $storedJson, string $incomingJson): string {
			$incoming = json_decode($incomingJson, true);
			$stored   = json_decode((string) $storedJson, true);

			if (!is_array($stored))   $stored = [];
			if (!is_array($incoming)) return $stored === [] ? '{}' : json_encode($stored);

			foreach ($incoming as $key => $value){
				if (!is_int($value) && !is_float($value)) continue;
				if (!array_key_exists($key, $stored)
					|| !is_numeric($stored[$key])
					|| $value > $stored[$key]){
					$stored[$key] = $value;
				}
			}
			return $stored === [] ? '{}' : json_encode($stored);
		}

		/** Union de deux listes : ce qui a été débloqué le reste débloqué. */
		private function mergeUnion(?string $storedJson, string $incomingJson): string {
			$incoming = json_decode($incomingJson, true);
			$stored   = json_decode((string) $storedJson, true);

			if (!is_array($stored))   $stored = [];
			if (!is_array($incoming)) $incoming = [];

			$merged = array_values(array_unique(array_merge($stored, $incoming), SORT_REGULAR));
			return json_encode($merged);
		}

		// =============================================================
		//  LIMITATION DE DÉBIT
		// =============================================================

		private function rateLimitDir(): string {
			return defined('SPY_RATELIMIT_DIR') ? (string) SPY_RATELIMIT_DIR : self::RATELIMIT_DIR_DEFAULT;
		}

		/**
		 * Incrémente le compteur $bucket et indique si la requête reste sous
		 * le plafond.
		 *
		 * Fenêtre fixe : le compteur repart à zéro RATELIMIT_WINDOW secondes
		 * après la PREMIÈRE requête de la fenêtre (et non glissante, ce qui
		 * coûterait un historique par client).
		 *
		 * Un fichier par compteur, verrouillé en écriture exclusive : deux
		 * requêtes simultanées du même client ne peuvent pas s'écraser.
		 */
		private function underLimit(string $bucket, int $max): bool {
			$dir = $this->rateLimitDir();

			if (!is_dir($dir) && !@mkdir($dir, 0700, true) && !is_dir($dir)){
				error_log('API SPY : répertoire de limitation inaccessible : ' . $dir);
				return self::RATELIMIT_FAIL_OPEN;
			}

			// 1 chance sur 200 de purger les compteurs périmés : évite
			// d'accumuler indéfiniment des fichiers sans tâche planifiée.
			if (random_int(1, 200) === 1){
				$this->purgeRateLimitFiles($dir);
			}

			// Le nom du fichier est un hachage : le seau peut contenir une
			// adresse IP, qui n'a pas à apparaître en clair sur le disque.
			$file = $dir . '/' . hash('sha256', $bucket) . '.json';
			$fp = @fopen($file, 'c+');
			if ($fp === false){
				error_log('API SPY : compteur illisible : ' . $file);
				return self::RATELIMIT_FAIL_OPEN;
			}

			try {
				if (!flock($fp, LOCK_EX)){
					return self::RATELIMIT_FAIL_OPEN;
				}

				$state = json_decode((string) stream_get_contents($fp), true);
				$now = time();

				if (!is_array($state) || !isset($state['start'], $state['count'])
					|| ($state['start'] + self::RATELIMIT_WINDOW) < $now){
					$state = ['start' => $now, 'count' => 0];
				}
				$state['count']++;

				ftruncate($fp, 0);
				rewind($fp);
				fwrite($fp, json_encode($state));
				fflush($fp);

				return $state['count'] <= $max;
			} finally {
				flock($fp, LOCK_UN);
				fclose($fp);
			}
		}

		/** Supprime les compteurs dont la fenêtre est close depuis longtemps. */
		private function purgeRateLimitFiles(string $dir): void {
			$cutoff = time() - (self::RATELIMIT_WINDOW * 2);
			foreach (glob($dir . '/*.json') ?: [] as $path){
				if (@filemtime($path) < $cutoff){
					@unlink($path);
				}
			}
		}

		/**
		 * Compte la requête et, si RATELIMIT_ENFORCE est actif, la refuse
		 * avec un 429 lorsque le plafond est dépassé.
		 *
		 * get_client_bucket() renvoie l'IPv4 entière ou le préfixe IPv6 /64
		 * (voir rest.php : sans cette normalisation, un client IPv6 change
		 * d'adresse à chaque requête et obtient un compteur neuf).
		 *
		 * En mode observation, la ligne journalisée a ce format :
		 *
		 *   API SPY : plafond post dépassé pour 132.227.207.63
		 *             (max 5000/600s) — NON appliqué (mode observation)
		 *
		 * Dépouillement :
		 *   grep 'plafond .* dépassé' error.log | sort | uniq -c | sort -rn
		 *
		 *   - dépassements de post / get / fetch
		 *       => plafonds trop bas pour l'usage réel, les relever ;
		 *   - dépassements de miss isolés, depuis une IP ne correspondant
		 *     à aucun établissement
		 *       => énumération en cours.
		 */
		private function enforceLimit(string $scope, int $max): void {
			$client = $this->get_client_bucket();
			if ($this->underLimit($scope . '|' . $client, $max)){
				return;
			}

			if (!self::RATELIMIT_ENFORCE){
				error_log(sprintf(
					'API SPY : plafond %s dépassé pour %s (max %d/%ds) — NON appliqué (mode observation)',
					$scope, $client, $max, self::RATELIMIT_WINDOW
				));
				return;
			}

			$this->_extra_headers['Retry-After'] = (string) self::RATELIMIT_WINDOW;
			$this->response('', 429);
		}

		// =============================================================
		//  ROUTAGE
		// =============================================================

		public function processApi(){
			// Entretien opportuniste de l'index : toute requête, quelle
			// qu'elle soit, est l'occasion de vérifier sa fraîcheur. Rien
			// ne tourne en tâche de fond.
			$this->scheduleIndexMaintenance();

			$method = $this->get_request_method();

			if($method == "POST"){
				// Garde commune à tous les POST : refuser si le contenu
				// n'est pas du type attendu
				$contentType = $_SERVER["CONTENT_TYPE"] ?? '';
				if(!str_contains($contentType, "application/x-www-form-urlencoded") && !str_contains($contentType, "application/json")){
					$this->response('',406);
					return;
				}

				if (isset($_GET['competencies']))
					$this->handleCompetencies();   // analyse d'un niveau
				else
					$this->handlePost();           // sauvegarde de progression
			}
			else if($method == "GET"){
				$this->handleGet();
			}
			else{
				$this->response('',406);
			}
		}

		// -------------------------------------------------------------
		//  POST : sauvegarde de la progression
		// -------------------------------------------------------------

		private function handlePost(): void {
			$this->enforceLimit('post', self::RATELIMIT_POST);

			// Le corps est du JSON brut : ne PAS le passer dans urldecode(),
			// qui corromprait toute séquence %XX légitime et changerait les
			// '+' en espaces. Un pseudo contenant « 100% » cassait le décodage.
			$jsonBody = file_get_contents('php://input');
			$tableBody = $this->jsonToArray($jsonBody);

			// --- champs requis ---
			$required = ['idSession', 'birthYear', 'isTeacher', 'progression', 'highScore', 'settings', 'unlockedAvatars', 'avatarSelected'];
			$missing = [];
			if (is_array($tableBody)){
				foreach ($required as $field){
					if (!isset($tableBody[$field])) $missing[] = $field;
				}
			} else {
				$missing = $required;
			}

			if ($missing !== []){
				// On ne renvoie QUE les noms des champs manquants. L'ancienne
				// version renvoyait le corps reconstruit, donc reflétait une
				// entrée entièrement contrôlée par l'appelant.
				$this->response(json_encode(['missing' => $missing]), 417);
				return;
			}

			$sessionId = $this->normalizeSessionId($tableBody['idSession']);
			if ($sessionId === null){
				$this->response(json_encode(['error' => 'malformed idSession']), 400);
				return;
			}

			// --- normalisation ---
			// Unity attend des dictionnaires : {} et non [] quand c'est vide
			$tableBody['progression'] = $this->encodeDict($tableBody['progression']);
			$tableBody['highScore']   = $this->encodeDict($tableBody['highScore']);
			$tableBody['settings']    = $this->encodeDict($tableBody['settings']);

			$tableBody['unlockedAvatars'] = is_string($tableBody['unlockedAvatars'])
				? $tableBody['unlockedAvatars']
				: json_encode($tableBody['unlockedAvatars']);

			// Rétrocompatibilité : champs absents des anciens clients
			$tableBody['currentScenario'] ??= "";
			$tableBody['levelToContinue'] ??= -1;

			// --- écriture ---
			$bdd = null;
			try {
				$bdd = getDb();
				$bdd->beginTransaction();

				// SELECT ... FOR UPDATE verrouille la ligne pour la durée de
				// la transaction. Sans lui, deux sauvegardes simultanées du
				// même joueur se recouvriraient : la seconde lirait l'état
				// d'AVANT la première et l'écraserait. Ce défaut existait
				// déjà avec REPLACE INTO.
				$sel = $bdd->prepare('SELECT Progression, HighScore, UnlockedAvatars, BirthYear, IsTeacher FROM SPY WHERE ID = :id FOR UPDATE');
				$sel->execute(['id' => $sessionId]);
				$current = $sel->fetch(PDO::FETCH_ASSOC);
				$sel->closeCursor();

				$isNew = ($current === false);

				$progression     = $this->mergeMonotonic($isNew ? null : $current['Progression'],     $tableBody['progression']);
				$highScore       = $this->mergeMonotonic($isNew ? null : $current['HighScore'],       $tableBody['highScore']);
				$unlockedAvatars = $this->mergeUnion    ($isNew ? null : $current['UnlockedAvatars'], $tableBody['unlockedAvatars']);

				// Année de naissance et statut enseignant : fixés à la
				// création du compte. Une requête ultérieure ne les change
				// pas — ils n'apparaissent pas non plus dans la clause
				// ON DUPLICATE KEY UPDATE ci-dessous.
				$birthYear = $isNew ? $this->normalizeScalar($tableBody['birthYear']) : $current['BirthYear'];
				$isTeacher = $isNew ? $this->normalizeScalar($tableBody['isTeacher']) : $current['IsTeacher'];

				// PRÉREQUIS EN BASE :
				//   - SPY.ID doit être clé primaire ou porter un index unique,
				//     sinon ON DUPLICATE KEY UPDATE insère des doublons ;
				//   - la table doit être en InnoDB, sinon la transaction et le
				//     FOR UPDATE n'ont aucun effet.
				// Les deux étaient déjà requis par REPLACE INTO.
				//   SHOW INDEX FROM SPY WHERE Key_name = 'PRIMARY';
				//   SHOW TABLE STATUS WHERE Name = 'SPY';
				$req = $bdd->prepare(
					'INSERT INTO SPY (ID, BirthYear, IsTeacher, Progression, HighScore, CurrentScenario, LevelToContinue, Settings, UnlockedAvatars, AvatarSelected, LastUpdate)
					 VALUES (:id, :birthYear, :isTeacher, :progression, :highScore, :currentScenario, :levelToContinue, :settings, :unlockedAvatars, :avatarSelected, :lastupdate)
					 ON DUPLICATE KEY UPDATE
					   Progression     = VALUES(Progression),
					   HighScore       = VALUES(HighScore),
					   CurrentScenario = VALUES(CurrentScenario),
					   LevelToContinue = VALUES(LevelToContinue),
					   Settings        = VALUES(Settings),
					   UnlockedAvatars = VALUES(UnlockedAvatars),
					   AvatarSelected  = VALUES(AvatarSelected),
					   LastUpdate      = VALUES(LastUpdate)'
				);
				$req->execute([
					'id'              => $sessionId,
					'birthYear'       => $birthYear,
					'isTeacher'       => $isTeacher,
					'progression'     => $progression,
					'highScore'       => $highScore,
					'currentScenario' => $tableBody['currentScenario'],
					'levelToContinue' => $this->normalizeScalar($tableBody['levelToContinue']),
					'settings'        => $tableBody['settings'],
					'unlockedAvatars' => $unlockedAvatars,
					'avatarSelected'  => $this->normalizeScalar($tableBody['avatarSelected']),
					'lastupdate'      => date('Y-m-d H:i:s'),
				]);
				$req->closeCursor();

				$bdd->commit();
				$this->response('', 200);
			} catch (PDOException $e) {
				if ($bdd !== null && $bdd->inTransaction()) $bdd->rollBack();
				// Le message PDO reste dans les journaux : il peut révéler la
				// structure de la base, il n'a rien à faire dans la réponse.
				error_log('API SPY (POST) : ' . $e->getMessage());
				$this->response('', 500);
			}
		}

		// -------------------------------------------------------------
		//  GET : lecture, liste de scénarios, proxy de fichier
		// -------------------------------------------------------------

		private function handleGet(): void {
			if (isset($_GET['idSession'])){
				$this->getProgression();
			}
			else if (isset($_GET['scenarioList'])){
				$data = file_get_contents("../StreamingAssets/WebGlData/ScenarioList.json");
				if ($data === false)
					$this->response('', 404);
				else
					$this->response($data, 200);
			}
			else if (isset($_GET['referentialList'])){
				$this->getReferentialList();
			}
			else if (isset($_GET['competencyIndex'])){
				$this->getCompetencyIndex();
			}
			else if (isset($_GET['file']) && is_string($_GET['file'])){
				$this->proxyFile($_GET['file']);
			}
			else {
				$this->response('', 404);
			}
		}

		private function getProgression(): void {
			$this->enforceLimit('get', self::RATELIMIT_GET);

			$sessionId = $this->normalizeSessionId($_GET['idSession']);
			if ($sessionId === null){
				// Un code mal formé est le motif typique d'un balayage
				// automatisé : il compte comme un échec.
				$this->enforceLimit('miss', self::RATELIMIT_GET_MISS);
				$this->response('', 400);
				return;
			}

			try {
				$bdd = getDb();
				// BirthYear et IsTeacher ne sont PAS servis : ce sont des
				// données personnelles de mineurs, et le client n'en a pas
				// besoin pour reprendre une partie. Le serveur les conserve
				// et les ignore à la mise à jour (voir handlePost), donc le
				// client peut leur donner une valeur de remplissage sans
				// risque d'écrasement.
				$req = $bdd->prepare('SELECT Progression, HighScore, CurrentScenario, LevelToContinue, Settings, UnlockedAvatars, AvatarSelected FROM SPY WHERE ID = :id');
				$req->execute(['id' => $sessionId]);
				$result = '';
				while ($donnees = $req->fetch())
					$result .= $donnees['Progression'] . "#SEP#" . $donnees['HighScore'] . "#SEP#" . $donnees['CurrentScenario'] . "#SEP#" . $donnees['LevelToContinue'] . "#SEP#" . $donnees['Settings'] . "#SEP#" . $donnees['UnlockedAvatars'] . "#SEP#" . $donnees['AvatarSelected'];
				$req->closeCursor();

				// Compteur d'échecs : un joueur touche presque toujours un
				// code existant, un balayage n'en touche jamais aucun. C'est
				// donc le meilleur signal d'énumération disponible.
				//
				// Incrémenté APRÈS la lecture pour ne pas pénaliser le cas
				// nominal : le client vérifie aussi la disponibilité d'un
				// nouveau code, ce qui produit un échec légitime par session
				// créée. Voir le dimensionnement des plafonds plus haut.
				if ($result === ''){
					$this->enforceLimit('miss', self::RATELIMIT_GET_MISS);
				}

				$this->response($result, 200);
			} catch (PDOException $e) {
				error_log('API SPY (GET) : ' . $e->getMessage());
				$this->response('', 500);
			}
		}

		private function proxyFile(string $url): void {
			$this->enforceLimit('fetch', self::RATELIMIT_FETCH);

			$content = $this->fetchFile($url);

			if ($content === false){
				$this->response('Unable to fetch file', 403);
				return;
			}

			// Le Content-Type distant n'est JAMAIS repris.
			//
			// Il était auparavant renvoyé tel quel, ce qui permettait à un
			// tiers de faire exécuter son HTML sous l'origine de ce serveur :
			//   …/index_new_v2.php?file=https://attaquant/x.html
			// Le script obtenu pouvait alors lire ce que le jeu stocke et
			// piloter l'API.
			//
			// Les clients Unity lisent les octets (downloadHandler.data pour
			// DialogSystem, .text pour ConnexionManager) et n'exploitent pas
			// ce champ : forcer un type opaque ne casse rien.
			$this->_content_type = 'application/octet-stream';
			$this->_extra_headers['Content-Disposition'] = 'attachment';
			$this->response($content, 200);
		}

		// =============================================================
		//  SERVICE D'ANALYSE DE COMPÉTENCES
		// =============================================================
		//
		// Externalisation de UtilityLobby.isCompetencyMatchWithLevel(),
		// jusqu'ici enfermée dans le client Unity. Le jeu, l'éditeur de
		// scénarios et les outils tiers partagent ainsi une seule
		// implémentation, qui ne peut plus diverger d'une version à
		// l'autre du client.
		//
		//   GET  ?referentialList
		//        => { "referentials": [ { name, id, count }, ... ] }
		//
		//   GET  ?competencyIndex       index précalculé de TOUTES les
		//                               missions livrées avec le jeu
		//        => {
		//             "generated": "2026-12-11T10:00:00+01:00",
		//             "fingerprint": "…",
		//             "levelCount": 109,
		//             "levels": {
		//               "Levels/Explorateur/Niveau03.xml": {
		//                 "SPY":  ["SPY_Fog", …],
		//                 "PIAF": ["C2.3", …]
		//               }
		//             }
		//           }
		//
		//        Les clés sont les chemins RELATIFS, tels que
		//        LevelsList.json et ScenarioList.json désignent les
		//        missions. Un objet vide signifie « analysée, aucune
		//        compétence » ; une mission absente de l'index n'a pas
		//        été analysée et relève de ?competencies.
		//
		//        Voir competencyIndex.php pour le calcul et sa mise à
		//        jour. Ce point d'entrée reste utile en parallèle de
		//        ?competencies, qui lui traite les missions que le
		//        serveur ne connaît pas : celle en cours d'édition, ou
		//        importée par URL.
		//
		//   POST ?competencies     corps JSON :
		//        {
		//          "referential": "SPY",       // nom du référentiel
		//          "level": "<level>…</level>",// XML du niveau
		//          "lang": "fr"                // facultatif : extrait la
		//                                      // description localisée
		//        }
		//        => {
		//             "referential": "SPY",
		//             "competencies": [
		//               { "key", "id", "parentKey", "description" },
		//               ...
		//             ]
		//           }
		//
		// Seules les compétences qui correspondent au niveau sont
		// renvoyées. Une compétence dont la règle est inévaluable est
		// écartée et journalisée : une ligne de référentiel mal saisie ne
		// fait pas échouer la requête entière.

		private function referentialPath(): string {
			return defined('SPY_REFERENTIAL_PATH') ? (string) SPY_REFERENTIAL_PATH : self::REFERENTIAL_PATH_DEFAULT;
		}

		private function competencyIndex(): CompetencyIndex {
			return new CompetencyIndex(
				defined('SPY_LEVELS_DIR') ? (string) SPY_LEVELS_DIR : self::LEVELS_DIR_DEFAULT,
				$this->referentialPath(),
				defined('SPY_CACHE_DIR')  ? (string) SPY_CACHE_DIR  : self::CACHE_DIR_DEFAULT
			);
		}

		/**
		 * Entretien opportuniste de l'index des compétences.
		 *
		 * Appelé au début de CHAQUE requête, quelle qu'elle soit. Le coût
		 * ordinaire est d'un seul appel à filemtime() : tant que l'index a
		 * été vérifié il y a moins d'une minute, on repart aussitôt.
		 *
		 * Quand une vérification est due, elle est repoussée APRÈS l'envoi
		 * de la réponse. Le joueur n'attend donc jamais, même la fois où
		 * l'index doit être entièrement reconstruit.
		 *
		 * LIMITE À CONNAÎTRE : fastcgi_finish_request() n'existe que sous
		 * PHP-FPM. Sous mod_php, le travail a lieu avant que la connexion
		 * ne soit fermée et le client attend la reconstruction (~300 ms),
		 * une fois par modification de contenu. Le reste du temps, le coût
		 * est le même dans les deux cas : un stat().
		 */
		private function scheduleIndexMaintenance(): void {
			$index = $this->competencyIndex();
			if (!$index->needsCheck()) return;

			// Le travail doit survivre à la fermeture de la connexion.
			ignore_user_abort(true);

			register_shutdown_function(static function () use ($index) {
				if (function_exists('fastcgi_finish_request')){
					fastcgi_finish_request();   // la réponse part maintenant
				}
				@set_time_limit(120);
				try {
					// Non bloquant : si un autre processus reconstruit
					// déjà, celui-ci n'a rien à faire.
					$index->refreshIfStale(false);
				} catch (Throwable $e) {
					// La réponse est déjà partie : une exception ici ne
					// doit produire qu'une ligne de journal.
					error_log('API SPY (index) : ' . $e->getMessage());
				}
			});
		}

		private function getCompetencyIndex(): void {
			$this->enforceLimit('index', self::RATELIMIT_GET);

			$index = $this->competencyIndex();
			$data = $index->read();

			if ($data === null){
				// Premier appel après une installation : on construit
				// maintenant, en attendant le verrou si un autre processus
				// s'en charge. Renvoyer un index vide se lirait « aucune
				// compétence nulle part », ce qui est pire que 300 ms
				// d'attente, une seule fois.
				$index->refreshIfStale(true);
				$data = $index->read();
			}

			if ($data === null){
				$this->_extra_headers['Retry-After'] = '5';
				$this->response(json_encode(['error' => 'index unavailable']), 503);
				return;
			}

			$this->response(json_encode($data, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES), 200);
		}

		private function getReferentialList(): void {
			try {
				$matcher = new CompetencyMatcher($this->referentialPath());
				$this->response(json_encode(
					['referentials' => $matcher->listReferentials()],
					JSON_UNESCAPED_UNICODE
				), 200);
			} catch (RuntimeException $e) {
				error_log('API SPY (référentiels) : ' . $e->getMessage());
				$this->response('', 500);
			}
		}

		private function handleCompetencies(): void {
			$this->enforceLimit('competencies', self::RATELIMIT_COMP);

			$body = $this->jsonToArray(file_get_contents('php://input'));
			if (!is_array($body)){
				$this->response(json_encode(['error' => 'malformed JSON body']), 400);
				return;
			}

			$level = $body['level'] ?? null;
			$name  = $body['referential'] ?? null;
			$lang  = $body['lang'] ?? null;

			$missing = [];
			if (!is_string($level) || $level === '') $missing[] = 'level';
			if (!is_string($name)  || $name  === '') $missing[] = 'referential';
			if ($missing !== []){
				$this->response(json_encode(['missing' => $missing]), 417);
				return;
			}

			// Le XML est analysé en mémoire : sans plafond, un seul envoi
			// suffirait à épuiser memory_limit.
			if (strlen($level) > self::MAX_LEVEL_SIZE){
				$this->response(json_encode(['error' => 'level too large', 'max' => self::MAX_LEVEL_SIZE]), 413);
				return;
			}

			if ($lang !== null && (!is_string($lang) || preg_match('/^[a-zA-Z-]{2,10}$/', $lang) !== 1)){
				$lang = null;   // code de langue douteux : on rend la description brute
			}

			$matcher = new CompetencyMatcher($this->referentialPath());

			// Le référentiel est vérifié AVANT l'analyse, pour distinguer
			// proprement « référentiel inconnu » (404) de « XML invalide »
			// (400) sans avoir à interpréter un message d'erreur.
			try {
				$available = $matcher->listReferentials();
			} catch (RuntimeException $e) {
				error_log('API SPY (compétences) : ' . $e->getMessage());
				$this->response('', 500);
				return;
			}

			$known = false;
			foreach ($available as $ref){
				if (strcasecmp($ref['name'], $name) === 0){ $known = true; break; }
			}
			if (!$known){
				// La liste est renvoyée : un outil tiers qui se trompe de
				// nom obtient immédiatement les valeurs acceptées.
				$this->response(json_encode([
					'error'       => 'unknown referential',
					'requested'   => $name,
					'referentials'=> array_column($available, 'name'),
				], JSON_UNESCAPED_UNICODE), 404);
				return;
			}

			try {
				$result = $matcher->evaluateLevel($level, $name, $lang);
			} catch (RuntimeException $e) {
				// Seul l'XML peut encore échouer à ce stade
				$this->response(json_encode(['error' => $e->getMessage()], JSON_UNESCAPED_UNICODE), 400);
				return;
			}

			$this->response(json_encode($result, JSON_UNESCAPED_UNICODE), 200);
		}

		/**
		 *	Encode JSON into array
		 */
		private function jsonToArray($data){
			if(is_string($data))
				return json_decode($data, true);
			return null;
		}

		// =============================================================
		//  RÉCUPÉRATION SÉCURISÉE DU FICHIER (anti-SSRF) — IPv4 et IPv6
		// =============================================================
		//
		// Chaîne de défense, dans l'ordre :
		//   1. forme de l'URL      : http/https seulement, pas d'identifiants
		//   2. résolution          : A et AAAA, via dns_get_record()
		//   3. filtrage            : toutes les adresses doivent être publiques
		//   4. épinglage           : curl ne voit QUE les adresses retenues
		//   5. plafond de taille   : abandon au-delà de max_file_size
		//   6. redirections        : suivies à la main, revalidées à chaque saut

		private function fetchFile(string $url){
			for ($i = 0; $i <= $this->max_redirects; $i++){

				if (!$this->validateUrlShape($url)){
					return false;
				}

				// parse_url conserve les crochets d'une IPv6 littérale :
				// « [2001:db8::1] ». On garde les deux formes.
				$hostInUrl = (string) parse_url($url, PHP_URL_HOST);
				$bareHost  = $this->stripBrackets($hostInUrl);
				$scheme    = strtolower((string) parse_url($url, PHP_URL_SCHEME));
				$port      = parse_url($url, PHP_URL_PORT) ?: ($scheme === 'https' ? 443 : 80);

				$addresses = $this->resolveHostSafely($bareHost);
				if ($addresses === null){
					return false;
				}

				$maxSize = $this->max_file_size;

				$opts = [
					CURLOPT_URL            => $url,
					CURLOPT_RETURNTRANSFER => true,
					CURLOPT_FOLLOWLOCATION => false, // redirections gérées à la main
					CURLOPT_TIMEOUT        => $this->timeout,
					CURLOPT_CONNECTTIMEOUT => $this->timeout,
					CURLOPT_SSL_VERIFYPEER => true,
					CURLOPT_SSL_VERIFYHOST => 2,
					CURLOPT_HEADER         => true,

					// Plafond de taille, en deux temps :
					//   MAXFILESIZE n'agit que si le serveur annonce un
					//   Content-Length ; le callback couvre les réponses en
					//   chunked, où la taille est inconnue à l'avance.
					CURLOPT_MAXFILESIZE    => $maxSize,
					CURLOPT_NOPROGRESS     => false,
					CURLOPT_XFERINFOFUNCTION => static function ($ch, $dlTotal, $dlNow, $ulTotal, $ulNow) use ($maxSize) {
						return ($dlTotal > $maxSize || $dlNow > $maxSize) ? 1 : 0; // non nul => abandon
					},
				];

				// ÉPINGLAGE ANTI-DNS-REBINDING
				//
				// curl ne pourra se connecter QU'AUX adresses déjà validées :
				// entre notre résolution et sa connexion, un second appel DNS
				// ne peut pas glisser une adresse interne.
				//
				// Inutile si l'hôte de l'URL est lui-même une IP littérale,
				// puisqu'aucune résolution n'a lieu.
				//
				// Les adresses IPv6 vont entre crochets (supporté depuis
				// curl 7.57), sans quoi le ':' du port serait ambigu. Le nom
				// d'hôte d'origine reste utilisé pour le SNI, pour l'en-tête
				// Host et pour la vérification du certificat.
				if (!filter_var($bareHost, FILTER_VALIDATE_IP)){
					$list = implode(',', array_map(
						static fn(string $ip): string => str_contains($ip, ':') ? "[$ip]" : $ip,
						$addresses
					));
					$opts[CURLOPT_RESOLVE] = ["$bareHost:$port:$list"];
				}

				// CURLOPT_PROTOCOLS est déprécié depuis PHP 8.4 / curl 7.85
				if (defined('CURLOPT_PROTOCOLS_STR')){
					$opts[CURLOPT_PROTOCOLS_STR] = 'http,https';
				} else {
					$opts[CURLOPT_PROTOCOLS] = CURLPROTO_HTTP | CURLPROTO_HTTPS;
				}

				$ch = curl_init();
				curl_setopt_array($ch, $opts);

				$response = curl_exec($ch);
				if ($response === false){
					error_log('API SPY (fetch) : ' . curl_error($ch));
					return false;
				}

				$httpCode    = curl_getinfo($ch, CURLINFO_HTTP_CODE);
				$headerSize  = curl_getinfo($ch, CURLINFO_HEADER_SIZE);
				$contentType = curl_getinfo($ch, CURLINFO_CONTENT_TYPE);
				// curl_close() inutile depuis PHP 8 (et déprécié en 8.5)
				unset($ch);

				// Redirection : la nouvelle URL repasse par TOUTE la chaîne de
				// validation au tour de boucle suivant. Suivre les
				// redirections avec FOLLOWLOCATION aurait court-circuité le
				// contrôle — c'est le contournement classique.
				if (in_array($httpCode, [301, 302, 303, 307, 308], true)){
					$headers = substr($response, 0, $headerSize);
					if (preg_match('/^Location:\s*(.+)$/mi', $headers, $matches)){
						$url = $this->resolveUrl($url, trim($matches[1]));
						if ($url === null) return false;
						continue;
					}
					return false;
				}

				if ($httpCode < 200 || $httpCode >= 300){
					return false;
				}

				$body = substr($response, $headerSize);
				if (strlen($body) > $maxSize){
					return false;
				}

				$this->lastContentType = (is_string($contentType) && $contentType !== '')
					? $contentType
					: 'application/octet-stream';

				return $body;
			}

			// Trop de redirections
			return false;
		}

		/**
		 * Résout une Location éventuellement relative contre l'URL courante.
		 * Renvoie null si elle est inexploitable.
		 */
		private function resolveUrl(string $base, string $location): ?string {
			$parts = parse_url($location);
			if ($parts === false) return null;

			// URL absolue : telle quelle (elle sera revalidée)
			if (isset($parts['scheme'], $parts['host'])) return $location;

			$baseParts = parse_url($base);
			if ($baseParts === false || !isset($baseParts['scheme'], $baseParts['host'])) return null;

			$prefix = $baseParts['scheme'] . '://' . $baseParts['host']
				. (isset($baseParts['port']) ? ':' . $baseParts['port'] : '');

			if (str_starts_with($location, '/')) return $prefix . $location;

			$path = $baseParts['path'] ?? '/';
			$dir = substr($path, 0, strrpos($path, '/') + 1);
			return $prefix . $dir . $location;
		}

		/** Retire les crochets d'une IPv6 littérale telle que parse_url la renvoie. */
		private function stripBrackets(string $host): string {
			if (strlen($host) > 1 && $host[0] === '[' && substr($host, -1) === ']'){
				return substr($host, 1, -1);
			}
			return $host;
		}

		/** Contrôle la forme de l'URL, sans toucher au DNS. */
		private function validateUrlShape(string $url): bool {
			$parts = parse_url($url);
			if ($parts === false || !isset($parts['scheme'], $parts['host'])){
				return false;
			}
			// http et https seulement : bloque file://, ftp://, gopher://…
			if (!in_array(strtolower($parts['scheme']), ['http', 'https'], true)){
				return false;
			}
			// Pas d'identifiants dans l'URL (http://user:pass@host) : ils
			// servent surtout à brouiller la lecture de l'hôte réel.
			if (isset($parts['user']) || isset($parts['pass'])){
				return false;
			}
			return true;
		}

		/**
		 * Résout un hôte en IPv4 ET IPv6, puis ne conserve que les adresses
		 * publiques. Renvoie null si l'hôte est inconnu ou si aucune adresse
		 * ne passe le filtre.
		 *
		 * TOUTES les adresses renvoyées par le DNS sont vérifiées, pas
		 * seulement la première : un hôte qui publierait à la fois une
		 * adresse publique et une adresse interne ne doit pas permettre
		 * d'atteindre la seconde. Celles qui restent sont ensuite épinglées
		 * dans curl, qui ne peut donc physiquement pas se connecter ailleurs.
		 */
		private function resolveHostSafely(string $host): ?array {
			// Hôte déjà littéral : rien à résoudre
			if (filter_var($host, FILTER_VALIDATE_IP)){
				return $this->isPublicIp($host) ? [$host] : null;
			}

			$found = [];

			// Deux appels séparés plutôt que DNS_A | DNS_AAAA : la
			// combinaison de types est documentée comme peu fiable selon
			// les plateformes.
			foreach ([DNS_A, DNS_AAAA] as $type){
				$records = @dns_get_record($host, $type);
				if (!is_array($records)) continue;
				foreach ($records as $record){
					$ip = $record['ip'] ?? $record['ipv6'] ?? null;
					if (is_string($ip) && $ip !== '') $found[] = $ip;
				}
			}

			// Repli : certains hébergeurs désactivent dns_get_record().
			// gethostbyname() ne rend que de l'IPv4, mais vaut mieux que rien.
			if ($found === []){
				$ip = gethostbyname($host);
				if ($ip !== $host) $found[] = $ip;
			}

			if ($found === []) return null;

			$safe = [];
			$rejected = 0;
			foreach (array_unique($found) as $ip){
				if ($this->isPublicIp($ip)){
					$safe[] = $ip;
				} else {
					$rejected++;
				}
			}

			// Un hôte qui publie des adresses internes mérite une trace :
			// c'est soit une erreur de configuration chez lui, soit une
			// tentative de SSRF.
			if ($rejected > 0){
				error_log(sprintf(
					'API SPY (fetch) : %d adresse(s) non routable(s) ignorée(s) pour %s',
					$rejected, $host
				));
			}

			if ($safe === []) return null;

			return array_slice($safe, 0, $this->max_addresses);
		}

		/** Adresse joignable sur l'Internet public, IPv4 comme IPv6. */
		private function isPublicIp(string $ip): bool {
			if (!filter_var($ip, FILTER_VALIDATE_IP, FILTER_FLAG_NO_PRIV_RANGE | FILTER_FLAG_NO_RES_RANGE)){
				return false;
			}
			return !$this->isExtraReservedIp($ip);
		}

		/**
		 * Plages réservées que les filtres PHP ne couvrent PAS.
		 *
		 * FILTER_FLAG_NO_PRIV_RANGE et NO_RES_RANGE couvrent déjà :
		 *   IPv4 : 10/8, 172.16/12, 192.168/16, 0/8, 127/8, 169.254/16, 240/4
		 *          — dont 169.254.169.254, les métadonnées AWS, GCP, Azure
		 *            et Oracle
		 *   IPv6 : ::1/128, ::/128, fe80::/10, fc00::/7
		 *
		 * PIÈGE VÉRIFIÉ : contrairement à ce que laisse entendre la
		 * documentation, ces filtres NE rejettent PAS les adresses
		 * IPv4-mappées. filter_var('::ffff:127.0.0.1', …) renvoie l'adresse.
		 * Or la pile réseau la route vers 127.0.0.1 — contournement direct.
		 * D'où les deux entrées IPv4-mappée et IPv4-translatée ci-dessous.
		 * Aucun enregistrement AAAA légitime n'utilise ces formes.
		 *
		 * Les blocs IPv6 ne sont plus décoratifs depuis que
		 * resolveHostSafely() résout les enregistrements AAAA.
		 *
		 * Le comparateur (matchesAny, dans rest.php) travaille sur la forme
		 * binaire via inet_pton, donc IPv4 et IPv6 indifféremment.
		 */
		private function isExtraReservedIp(string $ip): bool {
			static $blocks = [
				// --- IPv4 ---
				'100.64.0.0/10',   // CGNAT (RFC 6598) — métadonnées Alibaba sur 100.100.100.200
				'192.0.0.0/24',    // assignations de protocole IETF (RFC 6890), DS-Lite, NAT64
				'192.0.2.0/24',    // TEST-NET-1 (RFC 5737)
				'192.88.99.0/24',  // relais 6to4 anycast (RFC 7526, déprécié)
				'198.18.0.0/15',   // bancs de test (RFC 2544), parfois routés en interne
				'198.51.100.0/24', // TEST-NET-2 (RFC 5737)
				'203.0.113.0/24',  // TEST-NET-3 (RFC 5737)
				'224.0.0.0/4',     // multicast — 240/4 est couvert par PHP, pas 224/4

				// --- IPv6 ---
				'::/96',           // IPv4-compatible, déprécié
				'::ffff:0:0/96',   // IPv4-mappée : ::ffff:127.0.0.1 vise 127.0.0.1 — NON couvert par PHP
				'::ffff:0:0:0/96', // IPv4-translatée (SIIT, RFC 2765)
				'64:ff9b::/96',    // NAT64 (RFC 6052) : 64:ff9b::7f00:1 vise 127.0.0.1
				'64:ff9b:1::/48',  // NAT64 à usage local (RFC 8215)
				'100::/64',        // trou noir (RFC 6666)
				'2001::/32',       // Teredo (RFC 4380)
				'2001:20::/28',    // ORCHIDv2 (RFC 7343)
				'2001:db8::/32',   // documentation (RFC 3849)
				'2002::/16',       // 6to4 (RFC 3056) : 2002:7f00:1:: vise 127.0.0.1
				'5f00::/16',       // segment routing (RFC 9602)
				'ff00::/8',        // multicast
			];

			return $this->matchesAny($ip, $blocks);
		}
	}

	// Initiate Library
	$api = new Rest_Api;
	$api->processApi();
