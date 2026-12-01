using UnityEngine;
using FYFY;

public class LevelGenerator_wrapper : BaseWrapper
{
	public UnityEngine.GameObject LevelGO;
	public UnityEngine.GameObject scriptContainer;
	public TMPro.TMP_Text scenarioName;
	public TMPro.TMP_Text levelName;
	public UnityEngine.GameObject buttonExecute;
	public UnityEngine.Material[] groundMaterials;
	public UnityEngine.Material[] wallMaterials;
	public UnityEngine.Material[] wallMaterialsFade;
	public UnityEngine.GameObject executablePanelPrefab;
	public UnityEngine.GameObject cubeGroundPrefab;
	public UnityEngine.GameObject cubeWallPrefab;
	public AssetReferenceGameObjectWrapper argo;
	private void Start()
	{
		this.hideFlags = HideFlags.NotEditable;
		MainLoop.initAppropriateSystemField (system, "LevelGO", LevelGO);
		MainLoop.initAppropriateSystemField (system, "scriptContainer", scriptContainer);
		MainLoop.initAppropriateSystemField (system, "scenarioName", scenarioName);
		MainLoop.initAppropriateSystemField (system, "levelName", levelName);
		MainLoop.initAppropriateSystemField (system, "buttonExecute", buttonExecute);
		MainLoop.initAppropriateSystemField (system, "groundMaterials", groundMaterials);
		MainLoop.initAppropriateSystemField (system, "wallMaterials", wallMaterials);
		MainLoop.initAppropriateSystemField (system, "wallMaterialsFade", wallMaterialsFade);
		MainLoop.initAppropriateSystemField (system, "executablePanelPrefab", executablePanelPrefab);
		MainLoop.initAppropriateSystemField (system, "cubeGroundPrefab", cubeGroundPrefab);
		MainLoop.initAppropriateSystemField (system, "cubeWallPrefab", cubeWallPrefab);
		MainLoop.initAppropriateSystemField (system, "argo", argo);
	}

}
