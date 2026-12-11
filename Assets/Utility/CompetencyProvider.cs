using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Accès aux compétences d'une mission. Remplace entièrement
/// UtilityLobby.isCompetencyMatchWithLevel().
///
/// Deux chemins, selon que la mission est connue du serveur ou non :
///
///   GetFromIndex(uri, referentiel)   SYNCHRONE. Lecture de l'index
///                                    précalculé, chargé une fois au
///                                    démarrage. C'est le chemin des
///                                    missions livrées avec le jeu, donc
///                                    de l'écran-titre et de l'éditeur de
///                                    scénarios.
///
///   Analyse(xml, referentiel, cb)    ASYNCHRONE. Une requête au serveur,
///                                    pour une mission qu'il ne connaît
///                                    pas : celle en cours d'édition, ou
///                                    importée par URL.
///
/// Que les écrans multi-missions restent synchrones n'est pas un hasard :
/// ils ne manipulent que des missions de LevelsList.json / ScenarioList.json,
/// toutes présentes dans l'index. Aucune de leurs boucles ne devient un
/// aller-retour réseau.
/// </summary>
public static class CompetencyProvider
{
	// Même URL que les autres appels du jeu (SendStatements, ConnexionManager,
	// DialogSystem), où elle est écrite en dur six fois.
	public const string ApiUrl = "https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php";

	// URI absolue de la mission -> nom du référentiel -> clés des compétences.
	// Null tant que l'index n'a pas été chargé.
	private static Dictionary<string, Dictionary<string, HashSet<string>>> index = null;

	/// <summary>Date de génération de l'index, pour diagnostic.</summary>
	public static string IndexGenerated { get; private set; } = "";

	public static bool IndexLoaded => index != null;

	// -----------------------------------------------------------------
	//  Chargement de l'index
	// -----------------------------------------------------------------

	[Serializable]
	private class IndexPayload
	{
		public string generated;
		public string fingerprint;
		public int levelCount;
		// chemin RELATIF -> référentiel -> clés
		public Dictionary<string, Dictionary<string, List<string>>> levels;
	}

	/// <summary>
	/// Récupère l'index précalculé. À lancer au démarrage, en parallèle du
	/// chargement des missions.
	///
	/// En cas d'échec, l'index reste null : tout retombe alors sur
	/// Analyse(), qui est plus lent mais toujours correct. Le jeu
	/// fonctionne donc même si ce chargement échoue.
	/// </summary>
	public static IEnumerator LoadIndex()
	{
		using (UnityWebRequest www = UnityWebRequest.Get(ApiUrl + "?competencyIndex"))
		{
			yield return www.SendWebRequest();

			if (www.result != UnityWebRequest.Result.Success)
			{
				Debug.LogWarning("Index des compétences indisponible (" + www.responseCode + ") : " + www.error);
				yield break;
			}

			try
			{
				IndexPayload payload = JsonConvert.DeserializeObject<IndexPayload>(www.downloadHandler.text);
				if (payload == null || payload.levels == null)
				{
					Debug.LogWarning("Index des compétences illisible.");
					yield break;
				}

				// Les clés de l'index sont des chemins RELATIFS
				// (« Levels/Explorateur/Niveau03.xml »), ceux de
				// LevelsList.json. gameData.levels est en revanche indexé
				// par URI absolue. On fait la conversion une fois ici,
				// exactement comme ConnexionManager la fait au chargement
				// des missions.
				Dictionary<string, Dictionary<string, HashSet<string>>> built =
					new Dictionary<string, Dictionary<string, HashSet<string>>>();

				foreach (KeyValuePair<string, Dictionary<string, List<string>>> entry in payload.levels)
				{
					string absolute = new Uri(Application.streamingAssetsPath + "/" + entry.Key).AbsoluteUri;

					Dictionary<string, HashSet<string>> perReferential = new Dictionary<string, HashSet<string>>();
					if (entry.Value != null)
						foreach (KeyValuePair<string, List<string>> r in entry.Value)
							perReferential[r.Key] = new HashSet<string>(r.Value ?? new List<string>());

					built[absolute] = perReferential;
				}

				index = built;
				IndexGenerated = payload.generated ?? "";
				Debug.Log("Index des compétences : " + payload.levelCount + " mission(s), généré le " + IndexGenerated);

#if UNITY_EDITOR
				// Dans l'éditeur, les missions viennent du disque local
				// alors que l'index vient du serveur. Si tu as modifié des
				// missions sans les déployer, l'index est en retard sur ce
				// que tu vois. Cette date permet de s'en apercevoir.
				Debug.LogWarning("Index chargé depuis le serveur (généré le " + IndexGenerated +
					"). Il décrit les missions DÉPLOYÉES, pas tes fichiers locaux.");
#endif
			}
			catch (Exception e)
			{
				Debug.LogWarning("Index des compétences illisible : " + e.Message);
			}
		}
	}

	// -----------------------------------------------------------------
	//  Chemin synchrone : mission connue du serveur
	// -----------------------------------------------------------------

	/// <summary>
	/// Compétences d'une mission indexée, ou <c>null</c> si la mission
	/// n'est pas dans l'index (index non chargé, mission importée par URL,
	/// mission en cours d'édition).
	///
	/// Un ensemble VIDE signifie « analysée, aucune compétence ». La
	/// différence avec null compte : null veut dire « on ne sait pas ».
	/// </summary>
	public static HashSet<string> GetFromIndex(string levelUri, string referentialName)
	{
		if (index == null || levelUri == null) return null;

		if (!index.TryGetValue(levelUri, out Dictionary<string, HashSet<string>> perReferential))
			return null;

		// Référentiel présent mais sans clé : le serveur n'écrit l'entrée
		// que s'il y a au moins une compétence. L'absence vaut donc
		// « aucune compétence », pas « inconnu ».
		if (!perReferential.TryGetValue(referentialName, out HashSet<string> keys))
			return new HashSet<string>();

		return keys;
	}

	/// <summary>
	/// Raccourci : cette mission met-elle en jeu cette compétence ?
	/// Remplace littéralement les appels à isCompetencyMatchWithLevel()
	/// dans les écrans qui ne manipulent que des missions livrées.
	///
	/// Renvoie false si la mission n'est pas indexée — c'est le
	/// comportement attendu de ces écrans, qui ne traitent que des
	/// missions connues.
	/// </summary>
	public static bool Matches(string levelUri, Competency competency)
	{
		HashSet<string> keys = GetFromIndex(levelUri, competency.referentialName);
		// competency.name porte rawComp.key (voir CompetenciesLoader),
		// qui est la clé utilisée par le serveur.
		return keys != null && keys.Contains(competency.name);
	}

	// -----------------------------------------------------------------
	//  Chemin asynchrone : mission inconnue du serveur
	// -----------------------------------------------------------------

	[Serializable]
	private class AnalysisEntry
	{
		public string key;
		public string id;
		public string parentKey;
		public string description;
	}

	[Serializable]
	private class AnalysisResponse
	{
		public string referential;
		public List<AnalysisEntry> competencies;
	}

	/// <summary>
	/// Fait analyser une mission arbitraire par le serveur.
	/// </summary>
	/// <param name="onResult">
	/// clés des compétences retenues, ou <c>null</c> si le service est
	/// injoignable. Distinguer les deux importe : une liste vide signifie
	/// « aucune compétence identifiée », null signifie « on n'a pas pu
	/// demander ». Les afficher pareil tromperait l'auteur d'une mission.
	/// </param>
	public static IEnumerator Analyse(string levelXml, string referentialName, Action<HashSet<string>> onResult)
	{
		// Sérialisation par JsonConvert et non par concaténation : le XML
		// d'une mission contient guillemets, retours à la ligne et accents.
		string body = JsonConvert.SerializeObject(new
		{
			referential = referentialName,
			level = levelXml
		});

		// UnityWebRequest.Post() enverrait du form-urlencoded ; l'API
		// attend du JSON brut, d'où la construction manuelle.
		using (UnityWebRequest www = new UnityWebRequest(ApiUrl + "?competencies", UnityWebRequest.kHttpVerbPOST))
		{
			www.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
			www.downloadHandler = new DownloadHandlerBuffer();
			www.SetRequestHeader("Content-Type", "application/json");

			yield return www.SendWebRequest();

			if (www.result != UnityWebRequest.Result.Success)
			{
				Debug.LogWarning("Service de compétences injoignable (" + www.responseCode + ") : " + www.error);
				onResult(null);
				yield break;
			}

			HashSet<string> matchedKeys = new HashSet<string>();
			try
			{
				AnalysisResponse response = JsonConvert.DeserializeObject<AnalysisResponse>(www.downloadHandler.text);
				if (response != null && response.competencies != null)
					foreach (AnalysisEntry entry in response.competencies)
						matchedKeys.Add(entry.key);
			}
			catch (Exception e)
			{
				Debug.LogWarning("Réponse du service de compétences illisible : " + e.Message);
				onResult(null);
				yield break;
			}

			onResult(matchedKeys);
		}
	}
}
