using DIG.GBLXAPI;
using FYFY;
using Newtonsoft.Json;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web;
using System.Xml;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Networking;
using UnityEngine.Video;

/// <summary>
/// This manager manages connexion data requests
/// </summary>
public class ConnexionManager : FSystem
{
	private readonly Family f_localizationLoaded = FamilyManager.getFamily(new AllOfComponents(typeof(LocalizationLoaded)));
	private readonly Family f_sessionId = FamilyManager.getFamily(new AllOfComponents(typeof(TextMeshProUGUI)), new AnyOfTags("SessionId"));

	public GameObject prefabGameData;
	public GameObject loadingScreen;
	public TMP_Text logs;
	public GameObject forceLaunchButton;
	public TMP_Text progress;
	public TMP_Text SPYVersion;
	public GameObject RightPanel;

	public GameObject MainPanel;
	public GameObject TouchToContinue;

	public Transform CinematicPanel;

    public CurrentSettingsValues currentSettingsValues;

    private int webGL_fileLoaded = 0;
	private int webGL_fileToLoad = 0;
	private GameData gameData;
	private UserData userData;
	private UnityAction localCallback;
	private bool webGL_askToEnableSendSystem = false;
	private bool cinematicPlayed = false;

    /// <summary>Base32 Crockford : 32 symboles, sans I, L, O ni U.</summary>
    private const string ALPHABET = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>10 symboles × 5 bits = 50 bits d'entropie.</summary>
    public const int LENGTH = 10;

    /// <summary>Taille des groupes à l'affichage : "A1B2C 3D4E5".</summary>
    private const int GROUP = 5;

    private string loadLevelWithURL = "";

	[DllImport("__Internal")]
	private static extern void ShowHtmlImportSettings(); // call javascript

    [DllImport("__Internal")]
    private static extern void EnableTTS(); // call javascript

    [Serializable]
	public class WebGlScenarioList
	{
		public List<WebGlScenario> scenarios;
	}

	public static ConnexionManager instance;

    public ConnexionManager()
    {
        instance = this;
    }

    protected override void onStart()
	{
		SPYVersion.text = "V" + Application.version;

		GameObject go = GameObject.Find("GameData");
		if (go == null)
		{
			go = UnityEngine.Object.Instantiate(prefabGameData);
			go.name = "GameData";
		}
		gameData = go.GetComponent<GameData>();
		gameData.selectedScenario = "";
		gameData.levelToLoad = -1;
		userData = go.GetComponent<UserData>();
		// Reset user data
		userData.birthYear = "-1";
		userData.isTeacher = false;
        userData.progression = new Dictionary<string, int>();
		userData.highScore = new Dictionary<string, int>();
		userData.currentScenario = "";
		userData.levelToContinue = -1;
		userData.unlockedAvatars = new List<int>();
		userData.avatarSelected = 2; // Le troixième (robot de genre neutre) est celui par défaut
		userData.newAvatarAvailable = -1;

		if (webGL_askToEnableSendSystem)
			gameData.sendStatementEnabled = true;
		GameObjectManager.dontDestroyOnLoadAndRebind(gameData.gameObject);

		if (!GameObject.Find("GBLXAPI"))
		{
			if (!GBLXAPI.IsInit)
				GBLXAPI.Init(GBL_Interface.gblConfigs);
			GBLXAPI.debugMode = false;
		}
        else
        {
			// reset account
			GBL_Interface.playerName = "";
			GBL_Interface.userUUID = "";
		}

		// Désactivation du MainPanel le temps du chargement
		RightPanel.transform.parent.gameObject.SetActive(false);

		if (Application.platform == RuntimePlatform.WebGLPlayer)
		{
			ShowHtmlImportSettings();
			EnableTTS();
			// Ce mécanisme de touch est nécessaire en WebGL pour que les sons ou les vidéos puissent démarrer, sinon le navigateur bloque le son et la vidéo
			TouchToContinue.SetActive(true);
		}

        // Enable Loading screen
		loadingScreen.SetActive(true);

        MainLoop.instance.StartCoroutine(WaitLocalizationLoadedAndContinue());

        Pause = true;
	}

    private IEnumerator WaitLocalizationLoadedAndContinue()
	{
        yield return new WaitWhile(() => f_localizationLoaded.Count == 0);
		// check if we have to load streaming assets
		if (gameData.levels == null)
		{
			gameData.levels = new Dictionary<string, XmlNode>();
			gameData.scenarios = new Dictionary<string, WebGlScenario>();

            logs.text = "";
            progress.text = "0%";

			if (Application.platform == RuntimePlatform.WebGLPlayer)
			{
				// Load scenario and levels from server
				webGL_fileToLoad += 2;
				MainLoop.instance.StartCoroutine(GetScenarioWebRequest());
				MainLoop.instance.StartCoroutine(GetLevelsWebRequest());
			}
			else {
				// Load scenario and levels from disk
				ExploreDirectoryAndCount(Application.streamingAssetsPath);
				ExploreDirectoryAndCount(Application.persistentDataPath);
				// explore streaming asstets path
				yield return LoadLevelsAndScenarios(Application.streamingAssetsPath);
				// explore persistent data path
				yield return LoadLevelsAndScenarios(Application.persistentDataPath);
			}
		}
		// check if we have to load competencies (required for level analysis)
		if (gameData.rawReferentials.referentials.Count == 0)
		{
			webGL_fileToLoad++;
			string referentialsPath = new Uri(Application.streamingAssetsPath + "/Competencies/competenciesReferential.json").AbsoluteUri;
			yield return GetCompetenciesWebRequest(referentialsPath);
		}
        // Index précalculé des compétences par mission.
        if (!CompetencyProvider.IndexLoaded)
        {
            webGL_fileToLoad++;
            MainLoop.instance.StartCoroutine(LoadCompetencyIndex());
        }

        // wait level loading
        yield return WaitLoadingData();
        // Activation du MainPanel
        RightPanel.transform.parent.gameObject.SetActive(true);
        // affectation du loadingscreen au RightPanel
		loadingScreen.transform.SetParent(RightPanel.transform, false); // pas besoin de passer par GameObjectManager.setGameObjectParent(...) car avec le SetActive précédent, le FyfyBridge demandera automatiquement un Refresh du RightPanel

#if UNITY_EDITOR
        /*SPYVersion.transform.parent.parent.GetComponentInChildren<TMP_InputField>().text = "Mathieu";
        SPYVersion.transform.parent.parent.Find("MiddleBegin/ButtonConnexion").GetComponent<Button>().onClick.Invoke();*/
#endif
		}

	private IEnumerator WaitLoadingData()
	{
		// A chaque nouveau chargement on active l'écran de loading
		loadingScreen.SetActive(true);

		// Attendre une seconde pour laisser le temps à webGL_fileToLoad d'être initialisé par les différents scénarios de chargement
		yield return new WaitForSeconds(1f);

        yield return new WaitWhile(() => webGL_fileLoaded < webGL_fileToLoad);

		// and, if require, we can load requested level by URL
		if (loadLevelWithURL != "")
		{
			DataLevel dl = new DataLevel();
			if (loadLevelWithURL.StartsWith("http"))
			{
                dl.filePath = loadLevelWithURL;
                string url = loadLevelWithURL.ToLower().StartsWith("https://spy.lip6.fr")
                    ? loadLevelWithURL
                    // On passe par notre proxy pour charger une mission commençant par http qui n'est pas chez nous (spy.lip6.fr)
                    : "https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php?file=" + HttpUtility.UrlEncode(loadLevelWithURL);

                using (UnityWebRequest www = UnityWebRequest.Get(url))
                {
                    yield return www.SendWebRequest();
                    if (www.result == UnityWebRequest.Result.Success)
                    {
                        try
                        {
                            UtilityLobby.LoadLevelOrScenario(gameData, loadLevelWithURL, www.downloadHandler.text);
                        }
                        catch (Exception e)
                        {
                            logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + loadLevelWithURL + " => " + e.Message + "</color>\n" + logs.text;
                            Debug.Log("Parsing error:" + www.downloadHandler.text);
                        }
                    }
                    else
                    {
                        Debug.Log(www.result + " " + www.error);
                    }
                }
            }
			else
			{
				dl.filePath = new Uri(Application.persistentDataPath + "/" + loadLevelWithURL).AbsoluteUri;
				if (!gameData.levels.ContainsKey(dl.filePath))
					dl.filePath = new Uri(Application.streamingAssetsPath + "/" + loadLevelWithURL).AbsoluteUri;
			}
			dl.missionName = Path.GetFileNameWithoutExtension(dl.filePath);

			gameData.selectedScenario = UtilityLobby.testFromUrl;
			WebGlScenario test = new WebGlScenario();
			test.levels = new List<DataLevel> { dl };
			gameData.scenarios[UtilityLobby.testFromUrl] = test;
			gameData.levelToLoad = 0;
			GBL_Interface.playerName = UtilityLobby.testFromUrl;
			GBL_Interface.userUUID = UtilityLobby.testFromUrl;
			GameObjectManager.addComponent<AskToLoadScene>(MainLoop.instance.gameObject, new { sceneName = "MainScene" });
		}
		else
		{
			// Disable Loading screen
			loadingScreen.SetActive(false);
            yield return new WaitWhile(() => TouchToContinue.activeInHierarchy);
            // skip cinematic in editor or if already played
            if (!Application.isEditor && !cinematicPlayed)
			{
				// Enable cinematic panel
				CinematicPanel.gameObject.SetActive(true);
				// Wait end of cinematic
				VideoPlayer cinematicVideoPlayer = CinematicPanel.GetComponentInChildren<VideoPlayer>(true);
				cinematicVideoPlayer.url = "https://spy.lip6.fr/StreamingAssets/Video/VideoIntro" + (currentSettingsValues.values.currentLanguage == 1 ? "_en" : "_fr") + ".mp4";
				yield return new WaitWhile(() => !CinematicPanel.gameObject.activeInHierarchy);
				cinematicVideoPlayer.Prepare();
				yield return new WaitWhile(() => !cinematicVideoPlayer.isPrepared);
				cinematicVideoPlayer.time = 0;
				cinematicVideoPlayer.Play();
				yield return new WaitWhile(() => cinematicVideoPlayer.isPlaying);
				// Disable cinematic panel
				CinematicPanel.gameObject.SetActive(false);
            }
            cinematicPlayed = true;
        }
	}
    private IEnumerator LoadCompetencyIndex()
    {
        yield return CompetencyProvider.LoadIndex();
        // Succès OU échec : on incrémente dans les deux cas. Contrairement
        // aux autres chargements, celui-ci ne doit pas réessayer
        // indéfiniment ni bloquer le démarrage : si l'index manque, tout
        // retombe sur CompetencyProvider.Analyse(), plus lent mais correct.
        webGL_fileLoaded++;
    }

    private IEnumerator GetScenarioWebRequest()
    {
        string uri = new Uri(Application.streamingAssetsPath + "/WebGlData/ScenarioList.json").AbsoluteUri;
        while (true)
        {
			using (UnityWebRequest www = UnityWebRequest.Get(uri))
			{
				yield return www.SendWebRequest();

				if (www.result != UnityWebRequest.Result.Success)
				{
					logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + uri + "</color>\n" + logs.text;
					Debug.Log("(" + Utility.GetLocalizedString("Fail") + ") " + uri);
					yield return new WaitForSeconds(1f);
					if (webGL_fileLoaded < webGL_fileToLoad)
						logs.text = "<color=\"orange\">(" + Utility.GetLocalizedString("NewAttempt") + ") " + uri + "</color>\n" + logs.text;
					forceLaunchButton.SetActive(true);
				}
				else
				{
					webGL_fileLoaded++;
					logs.text = "<color=\"green\">(" + Utility.GetLocalizedString("Ok") + ") " + uri + "</color>\n" + logs.text;
					string scenarioJson = www.downloadHandler.text;
					WebGlScenarioList scenarioListRaw = JsonConvert.DeserializeObject<WebGlScenarioList>(scenarioJson);
					foreach (WebGlScenario scenarioRaw in scenarioListRaw.scenarios)
					{
						gameData.scenarios[scenarioRaw.key] = scenarioRaw;
						foreach (DataLevel levelPath in scenarioRaw.levels)
						{
							levelPath.filePath = new Uri(Application.streamingAssetsPath + "/" + levelPath.filePath).AbsoluteUri;
						}
					}
					break; // exit the loop
				}
			}
		}
    }

	private IEnumerator GetLevelsWebRequest()
    {
        string uri = new Uri(Application.streamingAssetsPath + "/WebGlData/LevelsList.json").AbsoluteUri;
        while (true)
        {
			using (UnityWebRequest www = UnityWebRequest.Get(uri))
			{
				yield return www.SendWebRequest();

				if (www.result != UnityWebRequest.Result.Success)
				{
					logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + uri + "</color>\n" + logs.text;
					Debug.Log("(" + Utility.GetLocalizedString("Fail") + ") " + uri);
					yield return new WaitForSeconds(1f);
					if (webGL_fileLoaded < webGL_fileToLoad)
						logs.text = "<color=\"orange\">(" + Utility.GetLocalizedString("NewAttempt") + ") " + uri + "</color>\n" + logs.text;
					forceLaunchButton.SetActive(true);
				}
				else
				{
					webGL_fileLoaded++;
					logs.text = "<color=\"green\">(" + Utility.GetLocalizedString("Ok") + ") " + uri + "</color>\n" + logs.text;
					string levelsJson = www.downloadHandler.text;
					WebGlScenario levelsListRaw = JsonUtility.FromJson<WebGlScenario>(levelsJson);
					webGL_fileToLoad += levelsListRaw.levels.Count;
					// try to load all levels in parallel
					foreach (DataLevel levelRaw in levelsListRaw.levels)
						MainLoop.instance.StartCoroutine(GetLevelOrScenario_WebRequest(new Uri(Application.streamingAssetsPath + "/" + levelRaw.filePath).AbsoluteUri));
					break; // exit the loop
				}
			}
        }
    }

	private void ExploreDirectoryAndCount(string path)
    {
        // try to load all child files
        string[] files = Directory.GetFiles(path, "*.xml");
        webGL_fileToLoad += files.Length;
        // explore subdirectories
        foreach (string directory in Directory.GetDirectories(path))
            ExploreDirectoryAndCount(directory);
    }

    private IEnumerator LoadLevelsAndScenarios(string path)
	{
		// try to load all child files
		string[] files = Directory.GetFiles(path, "*.xml");
		foreach (string fileName in files)
			yield return GetLevelOrScenario_WebRequest("file://" + fileName);

        // explore subdirectories
        foreach (string directory in Directory.GetDirectories(path))
			yield return LoadLevelsAndScenarios(directory);
	}

	private IEnumerator GetLevelOrScenario_WebRequest(string uri)
	{
		while (true)
        {
			using (UnityWebRequest www = UnityWebRequest.Get(uri))
			{
				yield return www.SendWebRequest();

				if (www.result != UnityWebRequest.Result.Success)
				{
					logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + uri + "</color>\n" + logs.text;
					Debug.Log("(" + Utility.GetLocalizedString("Fail") + ") " + uri);
					yield return new WaitForSeconds(1f);
					if (webGL_fileLoaded < webGL_fileToLoad)
						logs.text = "<color=\"orange\">(" + Utility.GetLocalizedString("NewAttempt") + ") " + uri + "</color>\n" + logs.text;
					forceLaunchButton.SetActive(true);
				}
				else
				{
					webGL_fileLoaded++;
					progress.text = Mathf.Floor(((float)webGL_fileLoaded / webGL_fileToLoad) * 100) + "%";
					logs.text = "<color=\"green\">(" + Utility.GetLocalizedString("Ok") + ") " + uri + "</color>\n" + logs.text;
					string xmlContent = www.downloadHandler.text;
					try
					{
						UtilityLobby.LoadLevelOrScenario(gameData, uri, xmlContent);
					}
					catch (Exception e)
					{
						logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + uri + " => " + e.Message + "</color>\n" + logs.text;
					}
					break; // exit the loop
				}
			}
		}
	}

	private IEnumerator GetCompetenciesWebRequest(string referentialsPath)
	{
		while (true)
        {
			using (UnityWebRequest www = UnityWebRequest.Get(referentialsPath))
			{
				yield return www.SendWebRequest();

				if (www.result != UnityWebRequest.Result.Success)
				{
					logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + referentialsPath + "</color>\n" + logs.text;
					Debug.Log("(" + Utility.GetLocalizedString("Fail") + ") " + referentialsPath);
					yield return new WaitForSeconds(1f);
					if (webGL_fileLoaded < webGL_fileToLoad)
						logs.text = "<color=\"orange\">(" + Utility.GetLocalizedString("NewAttempt") + ") " + referentialsPath + "</color>\n" + logs.text;
					forceLaunchButton.SetActive(true);
				}
				else
				{
					webGL_fileLoaded++;
					logs.text = "<color=\"green\">(" + Utility.GetLocalizedString("Ok") + ") " + referentialsPath + "</color>\n" + logs.text;
					try
					{
						gameData.rawReferentials = JsonUtility.FromJson<RawListReferential>(www.downloadHandler.text);
					}
					catch (Exception e)
					{
						logs.text = "<color=\"red\">(" + Utility.GetLocalizedString("Fail") + ") " + referentialsPath + " => " + Utility.getFormatedText(Utility.GetLocalizedString("RepositoryListBroken"), e.Message) + "</color>\n" + logs.text;
						Debug.Log("(" + Utility.GetLocalizedString("Fail") + ") " + referentialsPath);
					}
					break;
				}
			}
		}
	}

	// See ForceLaunch button
	public void ForceLaunch()
	{
		webGL_fileLoaded = webGL_fileToLoad;
	}

    /// <summary>
    /// Tire un nouveau code. Jamais dérivé du nom de machine ni de l'heure.
    /// </summary>
    private string Generate()
    {
        byte[] bytes = GetRandomBytes(LENGTH);

        StringBuilder sb = new StringBuilder(LENGTH);
        for (int i = 0; i < LENGTH; i++)
        {
            // 256 % 32 == 0 : le modulo n'introduit aucun biais.
            sb.Append(ALPHABET[bytes[i] % 32]);
        }
        return sb.ToString();
    }

    private byte[] GetRandomBytes(int count)
    {
        byte[] bytes = new byte[count];
        try
        {
            using (var rng = System.Security.Cryptography.RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
                return bytes;
            }
        }
        catch (Exception e)
        {
            // Repli : certaines versions d'IL2CPP/WebGL n'exposent pas de source
            // cryptographique. Guid.NewGuid() reste un GUID v4, soit 122 bits
            // d'aléa, largement au-dessus des 50 bits dont on a besoin ici.
            Debug.LogWarning("SessionCode : source cryptographique indisponible, repli sur Guid.NewGuid() — " + e.Message);

            int filled = 0;
            while (filled < count)
            {
                byte[] guid = Guid.NewGuid().ToByteArray();
                int take = Math.Min(guid.Length, count - filled);
                Array.Copy(guid, 0, bytes, filled, take);
                filled += take;
            }
            return bytes;
        }
    }

    /// <summary>
    /// Normalise un code saisi par un joueur : majuscules, espaces et tirets
    /// retirés, et confusions visuelles corrigées (O→0, I/L→1, U→V).
    ///
    /// Sans danger pour les anciens codes hexadécimaux : ils ne contiennent ni
    /// O, ni I, ni L, ni U.
    /// </summary>
    private string Normalize(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        StringBuilder sb = new StringBuilder(input.Length);
        foreach (char raw in input.ToUpperInvariant())
        {
            if (char.IsWhiteSpace(raw) || raw == '-' || raw == '_') continue;

            char c = raw;
            if (c == 'O') c = '0';
            else if (c == 'I' || c == 'L') c = '1';
            else if (c == 'U') c = 'V';

            if (ALPHABET.IndexOf(c) >= 0) sb.Append(c);
        }
        return sb.ToString();
    }

    /// <summary>Mise en forme pour l'affichage : "A1B2C 3D4E5".</summary>
    private string ForDisplay(string code)
    {
        if (string.IsNullOrEmpty(code)) return string.Empty;

        StringBuilder sb = new StringBuilder(code.Length + code.Length / GROUP);
        for (int i = 0; i < code.Length; i++)
        {
            if (i > 0 && i % GROUP == 0) sb.Append(' ');
            sb.Append(code[i]);
        }
        return sb.ToString();
    }

    private IEnumerator FindAvailableSessionId()
    {
        // Le code ne dérive plus du nom de machine ni de l'heure : il est tiré
        // aléatoirement (50 bits).
        string formatedString = Generate();

        logs.text = "";
        progress.text = "0%";
        while (true)
        {
            // Make a request to check if this sessionId is already used
            using (UnityWebRequest www = UnityWebRequest.Get("https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php?idSession=" + formatedString))
            {
                yield return www.SendWebRequest();

                if (www.result != UnityWebRequest.Result.Success)
                {
                    // 429 = plafond de requêtes atteint : inutile de marteler,
                    // on attend plus longtemps avant de réessayer.
                    long status = www.responseCode;
                    float wait = (status == 429) ? 30f : 2f;

                    logs.text = "<color=\"red\">" + Utility.getFormatedText(Utility.GetLocalizedString("FailedToCheckSessionCode"), formatedString) + "</color>\n" + logs.text;
                    Debug.Log(Utility.getFormatedText(Utility.GetLocalizedString("FailedToCheckSessionCode"), formatedString));
                    yield return new WaitForSeconds(wait);
                    if (webGL_fileLoaded < webGL_fileToLoad)
                        logs.text = "<color=\"orange\">" + Utility.getFormatedText(Utility.GetLocalizedString("RetryToCheckSessionCode"), formatedString) + "</color>\n" + logs.text;
                    forceLaunchButton.SetActive(true);
                }
                else
                {
                    // If content is "", means this sessionId is available
                    if (www.downloadHandler.text == "")
                    {
                        webGL_fileLoaded++;
                        GBL_Interface.playerName = formatedString;
                        GBL_Interface.userUUID = formatedString;

                        foreach (GameObject sID in f_sessionId)
                            sID.GetComponent<TMP_Text>().text = ForDisplay(formatedString);

                        // enregistrer cet ID dans la BD pour éviter les collisions
                        GameObjectManager.addComponent<SendUserData>(MainLoop.instance.gameObject);
                        break; // exit the loop
                    }

                    // CORRECTIF : le code était calculé AVANT la boucle et n'était
                    // jamais régénéré. Le commentaire annonçait « try to find
                    // another in next iteration », mais la boucle réessayait
                    // indéfiniment le même identifiant — boucle infinie garantie
                    // en cas de collision. On en tire un nouveau.
                    formatedString = Generate();
                }
            }
        }
    }

    // See ButtonConnexion button in ConnexionPanel in ConnexionScene scene
    public void GetProgression(TMP_InputField idSession)
	{
		webGL_fileToLoad = 1;
		webGL_fileLoaded = 0;
        // Majuscules, espaces et tirets retirés, confusions visuelles corrigées
        // (O→0, I/L→1, U→V). Sans effet sur les anciens codes hexadécimaux.
        string formatedString = Normalize(idSession.text);

		MainLoop.instance.StartCoroutine(GetProgressionWebRequest(formatedString));
		MainLoop.instance.StartCoroutine(WaitLoadingData());
	}

	// See ButtonNewGame button in ConnexionPanel panel in ConnexionScene scene
	public void NewGame()
	{
		webGL_fileToLoad = 1;
		webGL_fileLoaded = 0;
		
		MainLoop.instance.StartCoroutine(FindAvailableSessionId());
		MainLoop.instance.StartCoroutine(WaitLoadingData());
	}

	// See ButtonOkNoted button in ConnexionPanel panel in ConnexionScene scene
	public void SynchUserData()
	{
		GameObjectManager.addComponent<SendUserData>(MainLoop.instance.gameObject);
		MainLoop.instance.StartCoroutine(AnimCameraAndLoadTitleScreen());
	}

	private IEnumerator AnimCameraAndLoadTitleScreen()
    {
		RightPanel.SetActive(false);
		GameObjectManager.addComponent<ForceOpenDoor>(MainLoop.instance.gameObject);
        Animation anim = Camera.main.GetComponent<Animation>();
		anim.Play();
		yield return new WaitWhile(() => !anim.isPlaying);
        AnimationState state = anim["CameraMove"];
		yield return new WaitWhile(() => state.normalizedTime < 0.85f);
		GameObjectManager.addComponent<AskToLoadScene>(MainLoop.instance.gameObject, new { sceneName = "TitleScreen" });
	}

	private IEnumerator GetProgressionWebRequest(string idSession)
	{
		logs.text = "";
		progress.text = "0%";
		while (true)
        {
			using (UnityWebRequest www = UnityWebRequest.Get("https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php?idSession=" + idSession))
			{
				yield return www.SendWebRequest();
				if (www.result != UnityWebRequest.Result.Success)
				{
					logs.text = "<color=\"red\">" + Utility.getFormatedText(Utility.GetLocalizedString("FailedToRetrieveSessionData"), idSession) + "</color>\n" + logs.text;
					Debug.Log(Utility.getFormatedText(Utility.GetLocalizedString("FailedToRetrieveSessionData"), idSession));
					yield return new WaitForSeconds(1f);
					if (webGL_fileLoaded < webGL_fileToLoad)
						logs.text = "<color=\"orange\">" + Utility.getFormatedText(Utility.GetLocalizedString("NewAttemptToReceiveSessionData"), idSession) + "</color>\n" + logs.text;
					forceLaunchButton.SetActive(true);
				}
				else
				{
					webGL_fileLoaded++;
					if (www.downloadHandler.text == "")
					{
						// Unable to retrieve progress data
						localCallback = null;
						GameObjectManager.addComponent<MessageForUser>(MainLoop.instance.gameObject, new { message = Utility.getFormatedText(Utility.GetLocalizedString("UnableRetrieveProgressData"), idSession), OkButton = Utility.GetLocalizedString("TryAgain"), CancelButton = "", call = localCallback });
					}
					else
					{
						string[] stringSeparators = new string[] { "#SEP#" };
						string[] tokens = www.downloadHandler.text.Split(stringSeparators, StringSplitOptions.None);
						if (tokens.Length != 7)
						{
							// Session corrupted, ask to enter a new session code.
							localCallback = null;
							GameObjectManager.addComponent<MessageForUser>(MainLoop.instance.gameObject, new { message = Utility.GetLocalizedString("SessionCorrupted"), OkButton = Utility.GetLocalizedString("TryAgain"), CancelButton = "", call = localCallback });
						}
						else
						{
							// Session successfully loaded
							Debug.Log(www.downloadHandler.text);
							userData.progression = JsonConvert.DeserializeObject<Dictionary<string, int>>(tokens[0]);
							if (userData.progression == null)
								userData.progression = new Dictionary<string, int>();
							userData.highScore = JsonConvert.DeserializeObject<Dictionary<string, int>>(tokens[1]);
							if (userData.highScore == null)
								userData.highScore = new Dictionary<string, int>();
							userData.currentScenario = tokens[2];
							int levelToContinue;
							if (!Int32.TryParse(tokens[3], out levelToContinue))
								levelToContinue = -1;
							userData.levelToContinue = levelToContinue;
                            
							// données personnelles qui ne sont pas servies par le serveur, donc on met une valeur par défaut. Mettre cette valeur par défaut ne gène pas le serveur pour une prochaine mise à jour du profil, car côté sereur si la valeur est définie déjà en base pour ces deux champs, elle est ignorée et non mise à jour. Autrement dit, ces deux champs sont définis lors de la création du profil et ne peuvent ensuite plus être modifiés dans le jeu.
                            userData.birthYear = "hidden";
                            userData.isTeacher = false;

                            // Si le joueur n'a pas touché aux paramètres (pas d'import de settings et pas de modification via l'UI) on charge le jeu de paramètre de son profil, sinon on saute cette étape pour garder ces choix immédiats
                            if (tokens[6] != "{}" && !SettingsManager.instance.settingsUpdated)
							{
								SettingsManager.instance.ImportSettings(tokens[4]); // => permet de mettre à jour les PlayerPrefs à partir des nouvelles valeurs de manière à ce qu'au chargement de la scène, les bons settings soient pris en compte
							}
							userData.unlockedAvatars = JsonConvert.DeserializeObject<List<int>>(tokens[5]);
							if (userData.unlockedAvatars == null)
								userData.unlockedAvatars = new List<int>();
							int avatarSelected;
							if (!Int32.TryParse(tokens[6], out avatarSelected))
								avatarSelected = 2; // Le troisième est le robot non genré
							userData.avatarSelected = avatarSelected;
							userData.newAvatarAvailable = -1;
							GBL_Interface.playerName = idSession;
							GBL_Interface.userUUID = idSession;
							yield return AnimCameraAndLoadTitleScreen();
						}
					}
					break; // exit the loop
				}
			}
		}
	}

	// Fonction appelée depuis le javascript (voir Assets/WebGLTemplates/Custom/game.html) via le Wrapper du Système
	public void AskToLoadLevel(string levelToLoad)
	{
		loadLevelWithURL = levelToLoad;
	}

	// Fonction appelée depuis le javascript (voir Assets/WebGLTemplates/Custom/game.html) via le Wrapper du Système
	public void EnableSendStatement()
	{
		if (gameData == null)
			webGL_askToEnableSendSystem = true;
		else
			gameData.sendStatementEnabled = true;
	}

}