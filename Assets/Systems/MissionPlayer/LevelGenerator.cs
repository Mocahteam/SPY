using FYFY;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Xml;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

/// <summary>
/// Read XML file and load level
/// Need to be binded before UISystem
/// </summary>
public class LevelGenerator : FSystem {

	public static LevelGenerator instance;

	// Famille contenant les agents editables
	private readonly Family f_level = FamilyManager.getFamily(new AnyOfComponents(typeof(Position), typeof(CurrentAction)));
	private readonly Family f_draggableElement = FamilyManager.getFamily(new AnyOfComponents(typeof(ElementToDrag)));
	private readonly Family f_players = FamilyManager.getFamily(new AnyOfTags("Player"));
	private readonly Family f_lights = FamilyManager.getFamily(new AllOfComponents(typeof(Light)));
	private readonly Family f_executionPanels = FamilyManager.getFamily(new AllOfComponents(typeof(UIRootExecutor)), new AnyOfProperties(PropertyMatcher.PROPERTY.ACTIVE_IN_HIERARCHY));

	public GameObject LevelGO;
	private List<List<int>> map;
	private GameData gameData;
	private int nbAgentCreate = 0; // Nombre d'agents créés
	private int nbDroneCreate = 0; // Nombre de drones créés

	public GameObject scriptContainer;
	public TMP_Text scenarioName;
	public TMP_Text levelName;
	public GameObject buttonExecute;
	public Material[] groundMaterials;
	public Material[] wallMaterials;
	public Material[] wallMaterialsFade;

	// Prefabs chargés automatiquement
    public GameObject executablePanelPrefab;
    public GameObject cubeGroundPrefab;
    public GameObject cubeWallPrefab;

	// Prefabs chargés dynamiquement uniquement à la demande, utile pour gagner de la place en WebGl
	public AssetReferenceGameObjectWrapper argo;

    private List<AsyncOperationHandle<GameObject>> objectHandles = new List<AsyncOperationHandle<GameObject>>();
	private int asyncOperationCount = 0; // Nombre d'opérations asynchrones en cours (chargement des prefabs)

    [DllImport("__Internal")]
	private static extern void HideHtmlLoadMissions(); // call javascript

	public LevelGenerator()
	{
		instance = this;
	}

	protected override void onStart()
	{
		GameObject gameDataGO = GameObject.Find("GameData");
		if (gameDataGO == null)
			GameObjectManager.addComponent<AskToLoadScene>(MainLoop.instance.gameObject, new { sceneName = "ConnexionScene" });
		else
		{
			gameData = gameDataGO.GetComponent<GameData>();
			DataLevel levelToLoad = gameData.scenarios[gameData.selectedScenario].levels[gameData.levelToLoad];
			if (gameData.levels.ContainsKey(levelToLoad.filePath))
				XmlToLevel(gameData.levels[levelToLoad.filePath].OwnerDocument);
			else
                GameObjectManager.addComponent<NewEnd>(MainLoop.instance.gameObject, new { endType = NewEnd.Error });
			scenarioName.text = Utility.extractLocale(gameData.scenarios[gameData.selectedScenario].name);
			levelName.text = Utility.extractLocale(levelToLoad.missionName);

			if (Application.platform == RuntimePlatform.WebGLPlayer)
				HideHtmlLoadMissions();

			f_executionPanels.addEntryCallback(ComputeExecutionPanelWidth);
            GameObjectManager.addComponent<ActionPerformedForLRS>(LevelGO, new
			{
				verb = "launched",
				objectType = "level",
				activityExtensions = new Dictionary<string, string>() {
					{ "value", Utility.extractFileName(levelToLoad.filePath) },
					{ "context", gameData.selectedScenario },
					{ "progress", levelToLoad.missionName }
				}
			});
		}

		Pause = true;
	}

    protected override void onDestroy()
    {
        foreach (AsyncOperationHandle<GameObject> handle in objectHandles)
        {
            Addressables.Release(handle);
        }
    }

	private void ComputeExecutionPanelWidth(GameObject scriptContainer)
    {
		// Calcul de la largeur du panneau
		RectTransform panel = scriptContainer.transform.parent.parent.parent as RectTransform;
		// On force le recalcul du scriptContainer pour être sûr d'avoir la bonne taille
		LayoutRebuilder.MarkLayoutForRebuild(scriptContainer.transform as RectTransform);
		// On met à jour la largeur préférée et prenant en compte la place pour la scrollbar
		panel.GetComponent<LayoutElement>().preferredWidth = Mathf.Max(110, (scriptContainer.transform as RectTransform).rect.width + (scriptContainer.GetComponentInParent<ScrollRect>().verticalScrollbar.transform as RectTransform).rect.width);
	}

	// Read xml document and create all game objects
	public void XmlToLevel(XmlDocument doc)
	{
		gameData.totalActionBlocUsed = 0;
		gameData.totalStep = 0;
		gameData.totalExecute = 0;
		gameData.totalCoin = 0;
		gameData.levelToLoadScore = null;
		// check if dialogs are defined in the scenario
		bool dialogsOverrided = true;
		DataLevel levelToLoad = gameData.scenarios[gameData.selectedScenario].levels[gameData.levelToLoad];
		if (levelToLoad.overridedDialogs == null)
		{
			dialogsOverrided = false;
			levelToLoad.overridedDialogs = new List<Dialog>();
		}
		gameData.actionBlockLimit = new Dictionary<string, int>();
		map = new List<List<int>>();

		// remove comments
		Utility.removeComments(doc);

		XmlNode root = doc.ChildNodes[1];

		// check if dragdropDisabled node exists and set gamedata accordingly
		gameData.dragDropEnabled = doc.GetElementsByTagName("dragdropDisabled").Count == 0;

		gameData.fogEnabled = false;
		gameData.levelToLoadScore = new int[2] { 0, 0 };

		gameData.userExecutor = doc.GetElementsByTagName("userExecutor").Count > 0;

        foreach (XmlNode child in root.ChildNodes)
		{
			switch (child.Name)
			{
				case "map":
					ReadXMLMap(child);
					break;
				case "dialogs":
					if (!dialogsOverrided)
						Utility.readXMLDialogs(child, levelToLoad.overridedDialogs);
					break;
				case "executionLimit":
					int amount = int.Parse(child.Attributes.GetNamedItem("amount").Value);
					if (amount > 0)
					{
						GameObject amountGO = buttonExecute.transform.GetChild(0).gameObject;
						amountGO.SetActive(true);
						amountGO.GetComponentInChildren<TMP_Text>(true).text = "" + amount;
					}
					break;
				case "fog":
					// fog has to be enabled after agents
					gameData.fogEnabled = true;
					MainLoop.instance.StartCoroutine(DelayEnableFog());
					break;
				case "blockLimits":
					ReadXMLLimits(child);
					break;
				case "coin":
					CreateCoin(int.Parse(child.Attributes.GetNamedItem("posX").Value), int.Parse(child.Attributes.GetNamedItem("posY").Value));
					break;
				case "console":
					ReadXMLConsole(child);
					break;
				case "door":
					CreateDoor(int.Parse(child.Attributes.GetNamedItem("posX").Value), int.Parse(child.Attributes.GetNamedItem("posY").Value),
					(Direction.Dir)int.Parse(child.Attributes.GetNamedItem("direction").Value), int.Parse(child.Attributes.GetNamedItem("slotId").Value), int.Parse(child.Attributes.GetNamedItem("state").Value) != 0);
					break;
				case "robot":
				case "guard":
				case "player": // backward compatibility
				case "enemy": // backward compatibility
					string nameAgentByUser = "";
					XmlNode agentName = child.Attributes.GetNamedItem("inputLine"); 
					if (agentName == null)
						agentName = child.Attributes.GetNamedItem("associatedScriptName"); // for backward compatibility
					if (agentName != null && agentName.Value != "")
						nameAgentByUser = agentName.Value;
					XmlNode skin = child.Attributes.GetNamedItem("skin");
					int skinNum = 0;
					if (skin != null)
						skinNum = int.Parse(skin.Value);
					CreateEntity(Utility.extractLocale(nameAgentByUser), int.Parse(child.Attributes.GetNamedItem("posX").Value), int.Parse(child.Attributes.GetNamedItem("posY").Value), (Direction.Dir)int.Parse(child.Attributes.GetNamedItem("direction").Value), child, skinNum);
					break;
				case "decoration":
					CreateDecoration(child.Attributes.GetNamedItem("name").Value, int.Parse(child.Attributes.GetNamedItem("posX").Value), int.Parse(child.Attributes.GetNamedItem("posY").Value), (Direction.Dir)int.Parse(child.Attributes.GetNamedItem("direction").Value));
					break;
				case "script":
					int tmpValue;
					UIRootContainer.SolutionType typeByUser = UIRootContainer.SolutionType.Undefined;
					XmlNode typeNode = child.Attributes.GetNamedItem("type");
					if (typeNode != null && int.TryParse(typeNode.Value, out tmpValue))
						typeByUser = (UIRootContainer.SolutionType)tmpValue;
					if (typeByUser != UIRootContainer.SolutionType.Hidden)
					{
						UIRootContainer.EditMode editModeByUser = UIRootContainer.EditMode.Locked;
						XmlNode editMode = child.Attributes.GetNamedItem("editMode");
						if (editMode != null && int.TryParse(editMode.Value, out tmpValue))
							editModeByUser = (UIRootContainer.EditMode)tmpValue;
						XmlNode name = child.Attributes.GetNamedItem("outputLine");
						if (name == null)
							name = child.Attributes.GetNamedItem("name"); // for retrocompatibility

						// Ask to create script
						/* We can't used :
						GameObjectManager.addComponent<ScriptToLoad>(MainLoop.instance.gameObject, new
						{
							scriptNode = child,
							scriptName = name.Value,
							editMode = editModeByUser,
							type = typeByUser
						});
						because we get exception "not IConvertible" when we try to get the component !!! something wrong with XmlNode attribute of ScriptToLoad component...
						Solution: we add ScriptToLoad component to the MainLoop immediately, we init each of its attributes and we ask to refresh the MainLoop to update families*/
						ScriptToLoad stl = MainLoop.instance.gameObject.AddComponent<ScriptToLoad>();
						stl.scriptNode = child;
						stl.scriptName = Utility.extractLocale(name.Value);
						stl.editMode = editModeByUser;
						stl.type = typeByUser;
                        GameObjectManager.refresh(MainLoop.instance.gameObject);
					}
					break;
				case "score":
					gameData.levelToLoadScore[0] = int.Parse(child.Attributes.GetNamedItem("threeStars").Value);
					gameData.levelToLoadScore[1] = int.Parse(child.Attributes.GetNamedItem("twoStars").Value);
					break;
			}
		}
		EraseMap();
		gameData.hideExit = doc.GetElementsByTagName("hideExits").Count > 0;
		gameData.omniscientView = doc.GetElementsByTagName("omniscientView").Count > 0;
        // On n'affiche pas les Exits si le fog est activé
        GenerateMap(gameData.hideExit || gameData.fogEnabled);
		MainLoop.instance.StartCoroutine(DelayGameLoaded());
	}

	private IEnumerator DelayGameLoaded()
	{
		yield return null;
		yield return null;
        yield return null; // Pour attendre que les scripts soient bien chargés avant de lancer l'événement GameLoaded
		yield return new WaitUntil(() => asyncOperationCount == 0); // On attend que toutes les opérations asynchrones soient terminées
        GameObjectManager.addComponent<GameLoaded>(MainLoop.instance.gameObject);
	}

	private IEnumerator DelayEnableFog()
	{
		yield return null;
		// Eteindre toutes les lumières de la scène
		foreach (GameObject light in f_lights)
			light.GetComponent<Light>().enabled = false;
		// Désactiver la skybox
		Camera.main.clearFlags = CameraClearFlags.SolidColor;
		// Allumer les lumières de tous les robots
		foreach (GameObject player in f_players) {
			Light[] lights = player.GetComponentsInChildren<Light>();
			foreach (Light light in lights)
				light.enabled = true;
		}
	}

	// read the map and create wall, ground, spawn and exit
	private void GenerateMap(bool hideExits){
		for (int y = 0; y< map.Count; y++){
			for(int x = 0; x < map[y].Count; x++){
				switch (map[y][x]){
					case -1: // void
						CreateWall(x, y, false);
						break;
					case 0: // Path
						CreateCell(x, y);
						break;
					case 1: // Wall
						CreateCell(x, y);
						CreateWall(x, y, true);
						break;
					case 2: // Spawn
						CreateCell(x, y);
						CreateSpawnExit(x, y,true);
						break;
					case 3: // Exit
						CreateCell(x, y);
						CreateSpawnExit(x, y,false, hideExits);
						break;
				}
			}
		}
	}

	// Créer une entité agent ou robot et y associer un panel container
	private void CreateEntity(string nameAgent, int gridX, int gridY, Direction.Dir direction, XmlNode xmlSrc, int skin){
		asyncOperationCount++;
        AsyncOperationHandle<GameObject>? agentHandle = null;
        switch (xmlSrc.Name)
        {
			case "robot":
			case "player": // backward compatibility
				// s'assurer que skin est dans les bornes autorisées
				skin = skin < 0 || skin >= argo.skinPrefabs.Length ? 0 : skin;
                // Création asynchrone d'un robot, si on ne passe pas par ce fil, l'objet n'est pas chargé en mémoire et on économise des octets (important en WebGl)
                agentHandle = argo.skinPrefabs[skin].InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 1.5f, -gridY * 3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
				break;
			case "guard":
			case "enemy": // backward compatibility
                // Création asynchrone d'un ennemi, si on ne passe pas par ce fil, l'objet n'est pas chargé en mémoire et on économise des octets (important en WebGl)
                agentHandle = argo.dronePrefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 4.4f, -gridY * 3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
				break;
        }
		if (!agentHandle.HasValue)
			return;
        // Une fois l'agent créé, on finit de l'initialiser
        agentHandle.Value.Completed += op => createEntityAsync(op, nameAgent, gridX, gridY, direction, xmlSrc);
        objectHandles.Add(agentHandle.Value);
	}

	private void createEntityAsync(AsyncOperationHandle<GameObject> handle, string nameAgent, int gridX, int gridY, Direction.Dir direction, XmlNode xmlSrc)
    {
        asyncOperationCount--;
        if (handle.Status != AsyncOperationStatus.Succeeded)
            return;

        GameObject entity = handle.Result;

        // Charger l'agent aux bonnes coordonées dans la bonne direction
        entity.GetComponent<Position>().x = gridX;
        entity.GetComponent<Position>().y = gridY;
        entity.GetComponent<Direction>().direction = direction;

        //add new container to entity
        ScriptRef scriptref = entity.GetComponent<ScriptRef>();
        GameObject executablePanel = GameObject.Instantiate<GameObject>(executablePanelPrefab, scriptContainer.gameObject.transform, false);
        // Associer à l'agent l'UI container
        scriptref.executablePanel = executablePanel;
        // Associer à l'agent le script container
        scriptref.executableScript = executablePanel.transform.Find("Scroll View/Viewport/ScriptContainer").gameObject;
        // Association de l'agent au script de gestion des fonctions
        executablePanel.GetComponentInChildren<LinkedWith>(true).target = entity;
        // Par défaut on désactive le panneau de traçage
        executablePanel.GetComponentInChildren<ToggleGroup>(true).gameObject.SetActive(false);

        // On va charger l'image et le nom de l'agent selon l'agent (robot, ennemi etc...)
        if (xmlSrc.Name == "robot" || xmlSrc.Name == "player")
        {
            nbAgentCreate++;
            // On nomme l'agent
            AgentEdit agentEdit = entity.GetComponent<AgentEdit>();
            if (nameAgent != "")
                agentEdit.associatedScriptName = nameAgent;
            else
                agentEdit.associatedScriptName = "Agent" + nbAgentCreate;

            // Affichage du nom de l'agent
            executablePanel.transform.Find("Header/agentName").GetComponent<TMP_Text>().text = agentEdit.associatedScriptName;
            executablePanel.GetComponentInChildren<UIRootExecutor>(true).scriptName = agentEdit.associatedScriptName;
            entity.GetComponentInChildren<TextMeshProUGUI>(true).text = agentEdit.associatedScriptName;
        }
        else if (xmlSrc.Name == "guard" || xmlSrc.Name == "enemy")
        {
            nbDroneCreate++;
            // Affichage du nom de l'agent
            if (nameAgent == "")
                nameAgent = "Drone " + nbDroneCreate;
            executablePanel.transform.Find("Header/agentName").GetComponent<TMP_Text>().text = nameAgent;
            executablePanel.GetComponentInChildren<UIRootExecutor>(true).scriptName = nameAgent;
            entity.GetComponentInChildren<TextMeshProUGUI>(true).text = nameAgent;
        }

        AgentColor ac = MainLoop.instance.GetComponent<AgentColor>();
        scriptref.executablePanel.transform.Find("Scroll View").GetComponent<Image>().color = ((xmlSrc.Name == "robot" || xmlSrc.Name == "player") ? ac.playerBackground : ac.droneBackground);

        executablePanel.SetActive(false);
        GameObjectManager.bind(executablePanel);
        GameObjectManager.bind(entity);

        if (xmlSrc.Name == "enemy" || xmlSrc.Name == "guard")
        {
            entity.GetComponent<DetectRange>().range = int.Parse(xmlSrc.Attributes.GetNamedItem("range").Value);
            entity.GetComponent<DetectRange>().selfRange = bool.Parse(xmlSrc.Attributes.GetNamedItem("selfRange").Value);
            entity.GetComponent<DetectRange>().type = (DetectRange.Type)int.Parse(xmlSrc.Attributes.GetNamedItem("typeRange").Value);
        }
    }

	private void CreateDoor(int gridX, int gridY, Direction.Dir orientation, int slotID, bool state)
    {
		asyncOperationCount++;
        // Création asynchrone d'une porte, si on ne passe pas par ce fil, l'objet n'est pas chargé en mémoire et on économise des octets (important en WebGl)
        AsyncOperationHandle<GameObject> doorHandle = argo.doorPrefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 3, -gridY * 3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
        // Une fois l'agent créé, on finit de l'initialiser
        doorHandle.Completed += (handle) =>
        {
            asyncOperationCount--;
            if (handle.Status != AsyncOperationStatus.Succeeded)
                return;
            GameObject door = handle.Result;
            ActivationSlot act = door.GetComponent<ActivationSlot>();
            act.slotID = slotID;
            act.state = state;
            door.GetComponent<Position>().x = gridX;
            door.GetComponent<Position>().y = gridY;
            door.GetComponent<Direction>().direction = orientation;
            GameObjectManager.bind(door);
        };
        objectHandles.Add(doorHandle);
    }

	private void CreateDecoration(string name, int gridX, int gridY, Direction.Dir orientation)
	{
		int index = 0;
		foreach (DecorationPrefab decoObj in gameData.decorationPrefabs)
		{
			if (decoObj.name == name)
				break;
			index++;
		}
		if (index >= gameData.decorationPrefabs.Count)
			index = 0; // fallback to first decoration if not found
		asyncOperationCount++;
        AsyncOperationHandle<GameObject> decorationHandle = gameData.decorationPrefabs[index].prefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 3, -gridY * 3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
        // Une fois l'agent créé, on finit de l'initialiser
        decorationHandle.Completed += (handle) =>
        {
            asyncOperationCount--;
            if (handle.Status != AsyncOperationStatus.Succeeded)
                return;
            GameObject decoration = handle.Result;
            decoration.GetComponent<Position>().x = gridX;
            decoration.GetComponent<Position>().y = gridY;
            decoration.GetComponent<Direction>().direction = orientation;
            GameObjectManager.bind(decoration);

        };
        objectHandles.Add(decorationHandle);
	}

	private void CreateConsole(int gridX, int gridY, List<int> slotIDs, Direction.Dir orientation)
	{
		asyncOperationCount++;
        // Création asynchrone d'une console, si on ne passe pas par ce fil, l'objet n'est pas chargé en mémoire et on économise des octets (important en WebGl)
        AsyncOperationHandle<GameObject> activableHandle = argo.activableConsolePrefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 3, -gridY * 3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
        // Une fois l'agent créé, on finit de l'initialiser
        activableHandle.Completed += (handle) =>
        {
            asyncOperationCount--;
            if (handle.Status != AsyncOperationStatus.Succeeded)
                return;
            GameObject activable = handle.Result;
            activable.GetComponent<Activable>().slotID = slotIDs;
            activable.GetComponent<Position>().x = gridX;
            activable.GetComponent<Position>().y = gridY;
            activable.GetComponent<Direction>().direction = orientation;
            GameObjectManager.bind(activable);
        };
        objectHandles.Add(activableHandle);
    }

	private void CreateSpawnExit(int gridX, int gridY, bool type, bool hideExit = false) {
		asyncOperationCount++;
		AsyncOperationHandle<GameObject>? spawnExitHandle = null;
		// Création asynchrone d'une console, si on ne passe pas par ce fil, l'objet n'est pas chargé en mémoire et on économise des octets (important en WebGl)
		if (type)
			spawnExitHandle = argo.teleporterSpawnPrefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 1.5f, -gridY * 3), Quaternion.Euler(-90, 0, 0), LevelGO.transform);
		else
			spawnExitHandle = argo.teleporterExitPrefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 1.5f, -gridY * 3), Quaternion.Euler(-90, 0, 0), LevelGO.transform);

		if (!spawnExitHandle.HasValue) {
			asyncOperationCount--;
            return;
		}
		// Une fois l'agent créé, on finit de l'initialiser
		spawnExitHandle.Value.Completed += (handle) =>
        {
            asyncOperationCount--;
            if (handle.Status != AsyncOperationStatus.Succeeded)
                return;
            GameObject spawnExit = handle.Result;
            if (hideExit)
            {
                Component.Destroy(spawnExit.GetComponent<Renderer>());
                Component.Destroy(spawnExit.GetComponent<ParticleSystem>());
            }

            spawnExit.GetComponent<Position>().x = gridX;
            spawnExit.GetComponent<Position>().y = gridY;
            GameObjectManager.bind(spawnExit);
        };
        objectHandles.Add(spawnExitHandle.Value);
	}

	private void CreateCoin(int gridX, int gridY){
		asyncOperationCount++;
        // Création asynchrone d'une pièce, si on ne passe pas par ce fil, l'objet n'est pas chargé en mémoire et on économise des octets (important en WebGl)
        AsyncOperationHandle<GameObject> coinHandle = argo.coinPrefab.InstantiateAsync(LevelGO.transform.position + new Vector3(gridX * 3, 3, -gridY * 3), Quaternion.Euler(90, 0, 0), LevelGO.transform);
        // Une fois l'agent créé, on finit de l'initialiser
        coinHandle.Completed += (handle) =>
        {
			asyncOperationCount--;
            if (handle.Status != AsyncOperationStatus.Succeeded)
                return;
            GameObject coin = handle.Result;
            coin.GetComponent<Position>().x = gridX;
            coin.GetComponent<Position>().y = gridY;
            GameObjectManager.bind(coin);
        };
        objectHandles.Add(coinHandle);
	}

	private void CreateCell(int gridX, int gridY){
		GameObject cell = GameObject.Instantiate<GameObject>(cubeGroundPrefab, LevelGO.transform.position + new Vector3(gridX*3,0,-gridY*3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
		if (UnityEngine.Random.Range(0f, 1f) > 0.9f)
		{
            MeshRenderer mr = cell.GetComponent<MeshRenderer>();
            Material[] mats = mr.sharedMaterials;
            mats[0] = groundMaterials[Random.Range(0, groundMaterials.Length)];
            mr.sharedMaterials = mats;
        }
		cell.transform.Rotate(Vector3.up, UnityEngine.Random.Range(0, 4) * 90);
		GameObjectManager.bind(cell);
	}

	private void CreateWall(int gridX, int gridY, bool visible = true){
		GameObject wall = GameObject.Instantiate<GameObject>(cubeWallPrefab, LevelGO.transform.position + new Vector3(gridX*3,3,-gridY*3), Quaternion.Euler(0, 0, 0), LevelGO.transform);
		wall.GetComponent<Position>().x = gridX;
		wall.GetComponent<Position>().y = gridY;
		if (!visible)
			wall.GetComponent<Renderer>().enabled = false;
		else
		{
			if (UnityEngine.Random.Range(0f, 1f) > 0.9f)
			{
				int choice = UnityEngine.Random.Range(0, wallMaterials.Length);

                MeshRenderer mr = wall.GetComponent<MeshRenderer>();
                Material[] mats = mr.sharedMaterials;
                mats[0] = wallMaterials[choice];
                mr.sharedMaterials = mats;

				WallMaterials wm = wall.GetComponent<WallMaterials>();
				wm.sideOpaque = wallMaterials[choice];
				wm.sideFade = wallMaterialsFade[choice];
			}
		}

		GameObjectManager.bind(wall);
	}

	private void EraseMap(){
		foreach( GameObject go in f_level){
			GameObjectManager.unbind(go.gameObject);
			GameObject.Destroy(go.gameObject);
		}
	}

	// Load the data of the map from XML
	private void ReadXMLMap(XmlNode mapNode){
		foreach(XmlNode lineNode in mapNode.ChildNodes){
			List<int> line = new List<int>();
			foreach(XmlNode cellNode in lineNode.ChildNodes){
				line.Add(int.Parse(cellNode.Attributes.GetNamedItem("value").Value));
			}
			map.Add(line);
		}
	}
	private GameObject GetLibraryItemByName(string itemName)
	{
		foreach (GameObject item in f_draggableElement)
			if (item.name == itemName)
				return item;
		return null;
	}

	private void ReadXMLLimits(XmlNode limitsNode){
		string actionName;
		foreach (XmlNode limitNode in limitsNode.ChildNodes)
		{
			actionName = limitNode.Attributes.GetNamedItem("blockType").Value;
			// check if a GameObject exists with the same name
			if (GetLibraryItemByName(actionName) && !gameData.actionBlockLimit.ContainsKey(actionName)){
				gameData.actionBlockLimit[actionName] = int.Parse(limitNode.Attributes.GetNamedItem("limit").Value);
			}
		}
	}

	private void ReadXMLConsole(XmlNode activableNode){
		List<int> slotsID = new List<int>();

		foreach(XmlNode child in activableNode.ChildNodes){
			slotsID.Add(int.Parse(child.Attributes.GetNamedItem("slotId").Value));
		}

		CreateConsole(int.Parse(activableNode.Attributes.GetNamedItem("posX").Value), int.Parse(activableNode.Attributes.GetNamedItem("posY").Value),
		 slotsID, (Direction.Dir)int.Parse(activableNode.Attributes.GetNamedItem("direction").Value));
	}
}
