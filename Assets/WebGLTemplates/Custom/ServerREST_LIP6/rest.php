<?php
/* =====================================================================
 *  rest.php — socle HTTP de l'API SPY
 *  Auteur d'origine : Arun Kumar Sekar. Adapté pour PHP 8.x.
 *  Modifications et extensions : Mathieu Muratet, ClaudeAI.
 * =====================================================================
 *
 *  RÉVISION SÉCURITÉ — récapitulatif des changements
 *
 *  1. IDENTIFICATION DU CLIENT
 *     REMOTE_ADDR par défaut. X-Forwarded-For n'est lu QUE derrière un
 *     proxy explicitement déclaré dans SPY_TRUSTED_PROXIES (notation CIDR
 *     acceptée). Cet en-tête est falsifiable : le croire sur parole
 *     permettrait de réinitialiser les compteurs de débit à volonté.
 *
 *  2. CLÉ DE LIMITATION NORMALISÉE
 *     IPv4 entière, IPv6 ramenée au préfixe /64. Sans cette
 *     normalisation, un client IPv6 change d'adresse à chaque requête
 *     et contourne tous les compteurs.
 *
 *  3. COMPARATEUR CIDR
 *     Sur la forme binaire (inet_pton), donc IPv4 et IPv6. Sert à la
 *     reconnaissance des proxies et, depuis index_new_v2.php, au
 *     filtrage des plages réservées. ip2long ne gérait que l'IPv4.
 *
 *  4. EN-TÊTES
 *     X-Content-Type-Options: nosniff et Referrer-Policy ajoutés. La
 *     ligne de statut HTTP/1.1 posée à la main a été retirée :
 *     http_response_code() suffit et évite une ligne incohérente
 *     derrière certains SAPI.
 *
 *  5. ORIGINES AUTORISÉES
 *     Réactivables par SPY_ALLOWED_ORIGINS, sans URL internes laissées
 *     en commentaire dans le dépôt.
 *
 *     RAPPEL : CORS ne protège QUE la lecture depuis une page tierce.
 *     L'en-tête Origin n'est pas envoyé hors navigateur, il est
 *     falsifiable, et un POST en application/x-www-form-urlencoded (ce
 *     qu'envoie UnityWebRequest.PostWwwForm) est une requête simple :
 *     aucune requête préliminaire n'est émise, le serveur traite le
 *     POST, et CORS ne masque que la réponse. Ce n'est en aucun cas une
 *     authentification.
 * ===================================================================== */

	class Rest_Rest {

		/**
		 * Origines autorisées. Tableau vide => Access-Control-Allow-Origin: *
		 * À renseigner depuis le fichier de configuration, PAS en dur dans ce fichier versionné :
		 *   define('SPY_ALLOWED_ORIGINS', ['https://exemple.tld']);
		 */
		private const DEFAULT_ALLOWED_ORIGINS = [];

		public array $_allow = array();
		public string $_content_type = "application/json";
		public $_request = array();

		/** En-têtes supplémentaires à émettre avec la réponse (nom => valeur) */
		protected array $_extra_headers = array();

		private string $_method = "";
		private int $_code = 200;

		private const STATUS_MESSAGES = array(
			100 => 'Continue',
			101 => 'Switching Protocols',
			200 => 'OK',
			201 => 'Created',
			202 => 'Accepted',
			203 => 'Non-Authoritative Information',
			204 => 'No Content',
			205 => 'Reset Content',
			206 => 'Partial Content',
			300 => 'Multiple Choices',
			301 => 'Moved Permanently',
			302 => 'Found',
			303 => 'See Other',
			304 => 'Not Modified',
			305 => 'Use Proxy',
			306 => '(Unused)',
			307 => 'Temporary Redirect',
			308 => 'Permanent Redirect',
			400 => 'Bad Request',
			401 => 'Unauthorized',
			402 => 'Payment Required',
			403 => 'Forbidden',
			404 => 'Not Found',
			405 => 'Method Not Allowed',
			406 => 'Not Acceptable',
			407 => 'Proxy Authentication Required',
			408 => 'Request Timeout',
			409 => 'Conflict',
			410 => 'Gone',
			411 => 'Length Required',
			412 => 'Precondition Failed',
			413 => 'Request Entity Too Large',
			414 => 'Request-URI Too Long',
			415 => 'Unsupported Media Type',
			416 => 'Requested Range Not Satisfiable',
			417 => 'Expectation Failed',
			429 => 'Too Many Requests',
			500 => 'Internal Server Error',
			501 => 'Not Implemented',
			502 => 'Bad Gateway',
			503 => 'Service Unavailable',
			504 => 'Gateway Timeout',
			505 => 'HTTP Version Not Supported');

		public function __construct(){
			$this->inputs();
		}

		public function get_referer(){
			return $_SERVER['HTTP_REFERER'] ?? '';
		}

		// ================================================================
		//  OUTILS D'ADRESSAGE
		// ================================================================

		/**
		 * Appartenance d'une IP à un bloc CIDR, IPv4 comme IPv6.
		 *
		 * La comparaison porte sur la forme binaire renvoyée par
		 * inet_pton : 4 octets en IPv4, 16 en IPv6. On compare les octets
		 * pleins avec strncmp, puis les bits restants avec un masque.
		 *
		 * ip2long(), qui servait auparavant, ne gère que l'IPv4.
		 */
		protected function ipInCidr(string $ip, string $cidr): bool {
			if (!str_contains($cidr, '/')){
				return $ip === $cidr;   // adresse exacte
			}

			[$subnet, $bitsStr] = explode('/', $cidr, 2);
			$bits = (int) $bitsStr;

			$ipPacked     = @inet_pton($ip);
			$subnetPacked = @inet_pton($subnet);
			if ($ipPacked === false || $subnetPacked === false) return false;

			// Familles différentes (4 octets contre 16) : aucune correspondance
			if (strlen($ipPacked) !== strlen($subnetPacked)) return false;
			if ($bits < 0 || $bits > strlen($ipPacked) * 8) return false;

			$wholeBytes = intdiv($bits, 8);
			$remainder  = $bits % 8;

			if ($wholeBytes > 0 && strncmp($ipPacked, $subnetPacked, $wholeBytes) !== 0){
				return false;
			}

			if ($remainder > 0){
				$mask = (~((1 << (8 - $remainder)) - 1)) & 0xFF;
				if ((ord($ipPacked[$wholeBytes]) & $mask) !== (ord($subnetPacked[$wholeBytes]) & $mask)){
					return false;
				}
			}
			return true;
		}

		/** Vrai si $ip correspond à l'une des entrées (adresse exacte ou CIDR). */
		protected function matchesAny(string $ip, array $entries): bool {
			foreach ($entries as $entry){
				if ($this->ipInCidr($ip, (string) $entry)) return true;
			}
			return false;
		}

		/**
		 * Adresse du client.
		 *
		 * REMOTE_ADDR uniquement par défaut. X-Forwarded-For n'est lu que
		 * si REMOTE_ADDR correspond à un proxy déclaré dans
		 * SPY_TRUSTED_PROXIES : sans cette vérification, n'importe qui
		 * poserait l'en-tête de son choix et obtiendrait un compteur de
		 * débit neuf à chaque requête.
		 *
		 * Dans la chaîne X-Forwarded-For, on retient l'adresse la plus à
		 * DROITE qui ne soit pas elle-même un proxy de confiance : tout ce
		 * qui est à gauche peut avoir été ajouté par le client.
		 *
		 * ÉTAT AU 09/12/2026 : vérifié avec whoami.php, spy.lip6.fr répond
		 * en direct (REMOTE_ADDR publique, aucun en-tête de transfert).
		 * SPY_TRUSTED_PROXIES doit donc rester indéfinie. Tant qu'elle
		 * l'est, rien ne peut casser : le code retombe sur REMOTE_ADDR,
		 * toujours présent.
		 */
		public function get_client_ip(): string {
			$remote = $_SERVER['REMOTE_ADDR'] ?? '0.0.0.0';
			$trusted = defined('SPY_TRUSTED_PROXIES') ? (array) SPY_TRUSTED_PROXIES : [];

			if ($trusted === [] || !$this->matchesAny($remote, $trusted)){
				return $remote;
			}
			if (!isset($_SERVER['HTTP_X_FORWARDED_FOR'])){
				return $remote;
			}

			// L'adresse la plus à droite qui ne soit pas elle-même un proxy de
			// confiance : tout ce qui est à gauche peut avoir été ajouté par le
			// client.
			$chain = explode(',', $_SERVER['HTTP_X_FORWARDED_FOR']);
			for ($i = count($chain) - 1; $i >= 0; $i--){
				$candidate = trim($chain[$i]);
				if ($this->matchesAny($candidate, $trusted)) continue;
				if (filter_var($candidate, FILTER_VALIDATE_IP)) return $candidate;
				break;
			}
			return $remote;
		}

		/**
		 * Clé de regroupement pour la limitation de débit.
		 *
		 * IPv4 : l'adresse entière.
		 * IPv6 : le préfixe /64 seulement.
		 *
		 * Un abonné dispose typiquement d'un /64 entier, soit 1,8 × 10^19
		 * adresses. Compter l'adresse complète reviendrait à lui offrir un
		 * compteur neuf à chaque requête : la limitation serait contournée
		 * sans aucun effort. Le /64 correspond à un foyer ou à un
		 * établissement, soit la même granularité qu'une IPv4 derrière NAT.
		 */
		public function get_client_bucket(): string {
			$ip = $this->get_client_ip();

			if (str_contains($ip, ':')){
				$packed = @inet_pton($ip);
				if ($packed !== false && strlen($packed) === 16){
					// 8 premiers octets = 64 bits de préfixe, le reste à zéro
					$prefix = inet_ntop(substr($packed, 0, 8) . str_repeat("\0", 8));
					if ($prefix !== false) return $prefix . '/64';
				}
			}
			return $ip;
		}

		// ================================================================
		//  REQUÊTE ET RÉPONSE
		// ================================================================

		public function response($data, $status){
			$this->_code = $status ? (int)$status : 200;
			$this->set_headers();
			echo $data;
			exit;
		}

		private function get_status_message(){
			// PHP 8 : un code absent du tableau génère un warning
			return self::STATUS_MESSAGES[$this->_code] ?? self::STATUS_MESSAGES[500];
		}

		public function get_request_method(){
			return $_SERVER['REQUEST_METHOD'] ?? 'GET';
		}

		private function allowed_origins(): array {
			return defined('SPY_ALLOWED_ORIGINS') ? (array) SPY_ALLOWED_ORIGINS : self::DEFAULT_ALLOWED_ORIGINS;
		}

		private function inputs(){
			// Contrôle d'origine, actif seulement si une liste est définie.
			// Rappel : ne protège que les requêtes émises par un navigateur.
			$origins = $this->allowed_origins();
			if ($origins !== [] && isset($_SERVER['HTTP_ORIGIN']) && !in_array($_SERVER['HTTP_ORIGIN'], $origins, true)){
				$this->response('', 406);
			}

			switch($this->get_request_method()){
				case "POST":
					$this->_request = $_POST;
					break;
				case "GET":
				case "DELETE":
					$this->_request = $_GET;
					break;
				case "PUT":
					parse_str(file_get_contents("php://input"), $this->_request);
					break;
				case "OPTIONS":
					$this->response('', 200);   // requête préliminaire CORS
					break;
				default:
					$this->response('', 406);
					break;
			}
		}

		private function set_headers(){
			http_response_code($this->_code);

			$origins = $this->allowed_origins();
			if ($origins === []){
				header('Access-Control-Allow-Origin: *');
			} else {
				$origin = $_SERVER['HTTP_ORIGIN'] ?? '';
				if (in_array($origin, $origins, true)){
					header('Access-Control-Allow-Origin: ' . $origin);
				}
				// Vary indispensable dès que la réponse dépend de l'origine,
				// sinon un cache partagé servirait la mauvaise en-tête.
				header('Vary: Origin');
			}

			header("Access-Control-Allow-Methods: GET, POST, OPTIONS");
			header('Access-Control-Allow-Headers: Content-Type');
			header('Access-Control-Max-Age: 600');

			// Empêche le navigateur de deviner un type plus permissif que
			// celui annoncé. Indispensable pour le proxy ?file=, qui renvoie
			// du contenu tiers en application/octet-stream.
			header('X-Content-Type-Options: nosniff');
			header('Referrer-Policy: no-referrer');

			header("Content-Type: ".$this->_content_type);

			foreach ($this->_extra_headers as $name => $value){
				header($name . ': ' . $value);
			}
		}
	}
