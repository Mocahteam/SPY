<?php
/* =====================================================================
 *  competencyIndex.php — index précalculé des compétences par mission
 *  spy.lip6.fr / ServerREST_LIP6/
 * =====================================================================
 *
 *  Les compétences d'une mission livrée avec le jeu sont une propriété
 *  FIXE du fichier : elles ne dépendent ni du joueur, ni de la partie, ni
 *  du moment. Les recalculer à chaque affichage — dans le client ou par
 *  une requête — c'est refaire un travail dont le résultat ne change
 *  jamais.
 *
 *  Cette classe calcule une fois pour toutes l'association
 *  mission -> compétences, pour tous les référentiels, et la sert comme
 *  un fichier statique.
 *
 * ---------------------------------------------------------------------
 *  QUAND L'INDEX EST RECALCULÉ
 * ---------------------------------------------------------------------
 *
 *  Pas de tâche planifiée : la fraîcheur est vérifiée à l'occasion des
 *  requêtes ordinaires de l'API. Trois niveaux, du moins cher au plus
 *  cher, pour que le coût reste négligeable :
 *
 *   1. needsCheck()   UN appel à filemtime() sur le fichier d'index.
 *                     Tant qu'il a été vérifié il y a moins de
 *                     CHECK_INTERVAL secondes, on ne fait rien.
 *                     C'est le cas de la quasi-totalité des requêtes.
 *
 *   2. fingerprint()  Balayage des niveaux : chemin, taille et date de
 *                     modification de chaque fichier, plus le
 *                     référentiel. ~110 appels à stat(), de l'ordre de
 *                     la milliseconde. Au plus une fois par
 *                     CHECK_INTERVAL.
 *
 *   3. build()        Analyse des ~110 missions × 4 référentiels :
 *                     environ 300 ms. Uniquement si l'empreinte a changé.
 *
 *  Pourquoi une empreinte et non la date la plus récente : restaurer une
 *  version antérieure d'une mission lui rend une date ANCIENNE. Un
 *  maximum de dates ne bougerait pas et l'index resterait faux. La
 *  liste complète (chemin, taille, date), elle, change.
 *
 * ---------------------------------------------------------------------
 *  CONCURRENCE
 * ---------------------------------------------------------------------
 *
 *  En début de cours, 150 clients arrivent en quelques secondes. Sans
 *  précaution, ils lanceraient 150 reconstructions simultanées.
 *
 *   - un verrou exclusif : un seul processus reconstruit, les autres
 *     passent leur chemin et servent l'index en place ;
 *   - une seconde vérification APRÈS l'obtention du verrou : celui qui
 *     attendait trouve le travail déjà fait et ne le refait pas ;
 *   - une écriture atomique (fichier temporaire puis rename) : aucun
 *     lecteur ne voit jamais un index à moitié écrit.
 * ===================================================================== */

require_once __DIR__ . '/competencies.php';

final class CompetencyIndex
{
	/**
	 * Délai minimal entre deux vérifications de fraîcheur, en secondes.
	 *
	 * C'est le retard maximal avec lequel une mission modifiée est prise
	 * en compte. Une minute est un bon compromis : assez court pour
	 * qu'un dépôt de fichier soit vu presque tout de suite, assez long
	 * pour que le balayage des ~110 fichiers soit invisible dans la
	 * charge.
	 */
	private const CHECK_INTERVAL = 60;

	/** Garde-fou : au-delà, on suppose une erreur de chemin. */
	private const MAX_LEVELS = 5000;

	private string $levelsDir;
	private string $referentialPath;
	private string $cacheDir;

	public function __construct(string $levelsDir, string $referentialPath, string $cacheDir)
	{
		$this->levelsDir       = rtrim($levelsDir, '/');
		$this->referentialPath = $referentialPath;
		$this->cacheDir        = rtrim($cacheDir, '/');
	}

	private function indexFile(): string { return $this->cacheDir . '/competencyIndex.json'; }
	private function lockFile():  string { return $this->cacheDir . '/competencyIndex.lock'; }

	// =================================================================
	//  LECTURE
	// =================================================================

	/**
	 * Index en cache, ou null s'il n'existe pas ou est illisible.
	 * @return array<string,mixed>|null
	 */
	public function read(): ?array
	{
		$raw = @file_get_contents($this->indexFile());
		if ($raw === false) return null;

		$data = json_decode($raw, true);
		return (is_array($data) && isset($data['levels'])) ? $data : null;
	}

	// =================================================================
	//  VÉRIFICATION DE FRAÎCHEUR
	// =================================================================

	/**
	 * Faut-il regarder de plus près ? Un seul stat().
	 *
	 * La date de modification du fichier d'index sert de « dernière
	 * vérification » : elle est remise à jour même quand rien n'a changé.
	 */
	public function needsCheck(): bool
	{
		$mtime = @filemtime($this->indexFile());
		if ($mtime === false) return true;              // pas encore d'index
		return (time() - $mtime) >= self::CHECK_INTERVAL;
	}

	/**
	 * Vérifie l'empreinte et reconstruit si nécessaire.
	 *
	 * @param bool $blocking true : attendre si un autre processus
	 *                       reconstruit déjà (pour une requête qui a
	 *                       besoin du résultat tout de suite).
	 *                       false : repartir aussitôt (pour l'entretien
	 *                       opportuniste en fin de requête).
	 * @return bool true si l'index est à jour au retour
	 */
	public function refreshIfStale(bool $blocking = false): bool
	{
		if (!$this->ensureCacheDir()) return false;

		$fingerprint = $this->fingerprint();
		if ($fingerprint === null) return false;        // répertoire illisible

		$current = $this->read();
		if ($current !== null && ($current['fingerprint'] ?? null) === $fingerprint){
			// Rien n'a changé : on note la vérification et on s'arrête.
			@touch($this->indexFile());
			return true;
		}

		return $this->rebuild($fingerprint, $blocking);
	}

	/**
	 * Empreinte de l'état des entrées : la liste triée des
	 * (chemin, taille, date) de toutes les missions, plus le référentiel.
	 *
	 * Null si le répertoire des missions est inaccessible — mieux vaut
	 * garder l'index en place que le remplacer par du vide.
	 */
	private function fingerprint(): ?string
	{
		$files = $this->listLevelFiles();
		if ($files === null) return null;

		$parts = [];
		foreach ($files as $relative => $absolute){
			$parts[] = $relative . ':' . (@filesize($absolute) ?: 0) . ':' . (@filemtime($absolute) ?: 0);
		}

		// Le référentiel compte autant qu'une mission : changer une règle
		// change les compétences de TOUTES les missions.
		$parts[] = 'referential:'
			. (@filesize($this->referentialPath) ?: 0) . ':'
			. (@filemtime($this->referentialPath) ?: 0);

		return hash('sha256', implode("\n", $parts));
	}

	/**
	 * Missions à indexer : tous les .xml sous le répertoire des niveaux.
	 *
	 * Le balayage du disque plutôt que la lecture de LevelsList.json est
	 * délibéré. Vérifié sur le dépôt : les missions référencées par
	 * ScenarioList.json sont incluses dans LevelsList.json, mais 9
	 * fichiers présents sur le disque ne figurent dans aucune des deux
	 * listes. Indexer depuis le disque couvre les deux manifestes et
	 * survit à l'ajout d'une mission à un scénario sans mise à jour de
	 * l'autre liste. Le surcoût est de quelques fichiers.
	 *
	 * @return array<string,string>|null chemin relatif => chemin absolu
	 */
	private function listLevelFiles(): ?array
	{
		if (!is_dir($this->levelsDir)) return null;

		$found = [];
		$iterator = new RecursiveIteratorIterator(
			new RecursiveDirectoryIterator($this->levelsDir, FilesystemIterator::SKIP_DOTS),
			RecursiveIteratorIterator::SELF_FIRST
		);

		foreach ($iterator as $file){
			if (!$file->isFile()) continue;
			if (strtolower($file->getExtension()) !== 'xml') continue;

			// Chemin relatif à la racine des StreamingAssets, donc de la
			// forme « Levels/Explorateur/Niveau03.xml » : c'est ainsi que
			// LevelsList.json et ScenarioList.json désignent les missions,
			// et le client sait déjà passer de là à l'URL absolue.
			// L'URL absolue elle-même serait un mauvais choix de clé :
			// elle contient la racine de déploiement, qui change à chaque
			// version.
			$relative = basename($this->levelsDir) . '/'
				. str_replace(DIRECTORY_SEPARATOR, '/', substr($file->getPathname(), strlen($this->levelsDir) + 1));

			$found[$relative] = $file->getPathname();
			if (count($found) > self::MAX_LEVELS) break;
		}

		ksort($found);   // ordre stable : l'empreinte ne doit pas dépendre du système de fichiers
		return $found;
	}

	// =================================================================
	//  RECONSTRUCTION
	// =================================================================

	private function rebuild(string $fingerprint, bool $blocking): bool
	{
		$lock = @fopen($this->lockFile(), 'c');
		if ($lock === false){
			error_log('API SPY (index) : verrou inaccessible : ' . $this->lockFile());
			return false;
		}

		try {
			$flags = $blocking ? LOCK_EX : (LOCK_EX | LOCK_NB);
			if (!flock($lock, $flags)){
				// Un autre processus reconstruit déjà. En mode non
				// bloquant on le laisse faire : l'index en place reste
				// servi en attendant.
				return false;
			}

			// Seconde vérification, maintenant qu'on détient le verrou :
			// celui qui vient d'attendre trouve le travail déjà fait.
			$current = $this->read();
			if ($current !== null && ($current['fingerprint'] ?? null) === $fingerprint){
				return true;
			}

			$levels = $this->listLevelFiles();
			if ($levels === null) return false;

			$started = microtime(true);
			$matcher = new CompetencyMatcher($this->referentialPath);

			try {
				$referentials = array_column($matcher->listReferentials(), 'name');
			} catch (RuntimeException $e) {
				error_log('API SPY (index) : référentiel illisible : ' . $e->getMessage());
				return false;
			}

			$result  = [];
			$skipped = 0;

			foreach ($levels as $relative => $absolute){
				$xml = @file_get_contents($absolute);
				if ($xml === false || $xml === ''){ $skipped++; continue; }

				$perReferential = [];
				foreach ($referentials as $name){
					try {
						$evaluated = $matcher->evaluateLevel($xml, $name, null);
					} catch (RuntimeException $e) {
						// Mission au XML invalide : on la saute pour ce
						// référentiel plutôt que d'abandonner l'index
						// entier. Le client retombera sur ?competencies
						// pour cette mission-là.
						error_log(sprintf('API SPY (index) : %s / %s : %s', $relative, $name, $e->getMessage()));
						continue;
					}
					$keys = array_column($evaluated['competencies'], 'key');
					if ($keys !== []) $perReferential[$name] = $keys;
				}

				// Une mission sans aucune compétence est conservée avec un
				// objet vide : il faut pouvoir distinguer « analysée, rien
				// trouvé » de « absente de l'index ».
				$result[$relative] = (object) $perReferential;
			}

			$payload = [
				'generated'   => date('c'),
				'fingerprint' => $fingerprint,
				'levelCount'  => count($result),
				'durationMs'  => (int) round((microtime(true) - $started) * 1000),
				'levels'      => $result,
			];

			$ok = $this->writeAtomic(json_encode($payload, JSON_UNESCAPED_UNICODE | JSON_UNESCAPED_SLASHES));
			if ($ok){
				error_log(sprintf(
					'API SPY (index) : %d mission(s) indexée(s) en %d ms%s',
					count($result), $payload['durationMs'],
					$skipped > 0 ? sprintf(' (%d illisible(s))', $skipped) : ''
				));
			}
			return $ok;
		} finally {
			flock($lock, LOCK_UN);
			fclose($lock);
		}
	}

	/**
	 * Écriture atomique : fichier temporaire dans le MÊME répertoire,
	 * puis rename(). Sur un même système de fichiers, rename() est
	 * atomique : un lecteur voit soit l'ancien index, soit le nouveau,
	 * jamais un fichier à moitié écrit.
	 */
	private function writeAtomic(string $contents): bool
	{
		$tmp = $this->indexFile() . '.' . getmypid() . '.tmp';

		if (@file_put_contents($tmp, $contents) === false){
			error_log('API SPY (index) : écriture impossible dans ' . $this->cacheDir);
			@unlink($tmp);
			return false;
		}
		if (!@rename($tmp, $this->indexFile())){
			error_log('API SPY (index) : rename impossible vers ' . $this->indexFile());
			@unlink($tmp);
			return false;
		}
		return true;
	}

	private function ensureCacheDir(): bool
	{
		if (is_dir($this->cacheDir)) return true;
		if (@mkdir($this->cacheDir, 0700, true) || is_dir($this->cacheDir)) return true;

		error_log('API SPY (index) : répertoire de cache inaccessible : ' . $this->cacheDir);
		return false;
	}
}
