using UnityEngine;
using FYFY;

public class ParamCompetenceSystem_wrapper : BaseWrapper
{
	public UnityEngine.GameObject panelInfoComp;
	public UnityEngine.GameObject CompetencyToggle;
	public UnityEngine.GameObject ContentCompMenu;
	public UnityEngine.GameObject compatibleLevelsPanel;
	public UnityEngine.GameObject competenciesPanel;
	public UnityEngine.GameObject levelCompatiblePrefab;
	public UnityEngine.GameObject contentListOfCompatibleLevel;
	public UnityEngine.GameObject contentInfoCompatibleLevel;
	public UnityEngine.GameObject hookedMission;
	public UnityEngine.GameObject contentScenario;
	public UnityEngine.UI.Button testLevelBt;
	public UnityEngine.UI.Button addToScenario;
	public UnityEngine.GameObject savingPanel;
	public UnityEngine.GameObject editBriefingPanel;
	public TMPro.TMP_InputField scenarioAbstract;
	public TMPro.TMP_InputField scenarioName;
	public UnityEngine.GameObject loadingScenarioContent;
	public UnityEngine.GameObject mainCanvas;
	public TMPro.TMP_InputField levelFilterByName;
	public UnityEngine.UI.Button closeBriefing;
	public CurrentSettingsValues currentSettingsValues;
	public UnityEngine.GameObject ScenarioAvailablePrefab;
	public UnityEngine.UI.Image miniView;
	private void Start()
	{
		this.hideFlags = HideFlags.NotEditable;
		MainLoop.initAppropriateSystemField (system, "panelInfoComp", panelInfoComp);
		MainLoop.initAppropriateSystemField (system, "CompetencyToggle", CompetencyToggle);
		MainLoop.initAppropriateSystemField (system, "ContentCompMenu", ContentCompMenu);
		MainLoop.initAppropriateSystemField (system, "compatibleLevelsPanel", compatibleLevelsPanel);
		MainLoop.initAppropriateSystemField (system, "competenciesPanel", competenciesPanel);
		MainLoop.initAppropriateSystemField (system, "levelCompatiblePrefab", levelCompatiblePrefab);
		MainLoop.initAppropriateSystemField (system, "contentListOfCompatibleLevel", contentListOfCompatibleLevel);
		MainLoop.initAppropriateSystemField (system, "contentInfoCompatibleLevel", contentInfoCompatibleLevel);
		MainLoop.initAppropriateSystemField (system, "hookedMission", hookedMission);
		MainLoop.initAppropriateSystemField (system, "contentScenario", contentScenario);
		MainLoop.initAppropriateSystemField (system, "testLevelBt", testLevelBt);
		MainLoop.initAppropriateSystemField (system, "addToScenario", addToScenario);
		MainLoop.initAppropriateSystemField (system, "savingPanel", savingPanel);
		MainLoop.initAppropriateSystemField (system, "editBriefingPanel", editBriefingPanel);
		MainLoop.initAppropriateSystemField (system, "scenarioAbstract", scenarioAbstract);
		MainLoop.initAppropriateSystemField (system, "scenarioName", scenarioName);
		MainLoop.initAppropriateSystemField (system, "loadingScenarioContent", loadingScenarioContent);
		MainLoop.initAppropriateSystemField (system, "mainCanvas", mainCanvas);
		MainLoop.initAppropriateSystemField (system, "levelFilterByName", levelFilterByName);
		MainLoop.initAppropriateSystemField (system, "closeBriefing", closeBriefing);
		MainLoop.initAppropriateSystemField (system, "currentSettingsValues", currentSettingsValues);
		MainLoop.initAppropriateSystemField (system, "ScenarioAvailablePrefab", ScenarioAvailablePrefab);
		MainLoop.initAppropriateSystemField (system, "miniView", miniView);
	}

	public void UpdateCompetencies()
	{
		MainLoop.callAppropriateSystemMethod (system, "UpdateCompetencies", null);
	}

	public void ResetFilters()
	{
		MainLoop.callAppropriateSystemMethod (system, "ResetFilters", null);
	}

	public void FilterCompatibleLevels(System.Boolean nameFiltering)
	{
		MainLoop.callAppropriateSystemMethod (system, "FilterCompatibleLevels", nameFiltering);
	}

	public void DisplayLoadingPanel(System.String filter)
	{
		MainLoop.callAppropriateSystemMethod (system, "DisplayLoadingPanel", filter);
	}

	public void LoadScenario()
	{
		MainLoop.callAppropriateSystemMethod (system, "LoadScenario", null);
	}

	public void OnScenarioSelected(UnityEngine.GameObject go)
	{
		MainLoop.callAppropriateSystemMethod (system, "OnScenarioSelected", go);
	}

	public void RefreshLevelInfo()
	{
		MainLoop.callAppropriateSystemMethod (system, "RefreshLevelInfo", null);
	}

	public void AddCurrentLevelToScenario()
	{
		MainLoop.callAppropriateSystemMethod (system, "AddCurrentLevelToScenario", null);
	}

	public void InfoCompetence(Competency comp)
	{
		MainLoop.callAppropriateSystemMethod (system, "InfoCompetence", comp);
	}

	public void SaveScenario(TMPro.TMP_InputField scenarioName)
	{
		MainLoop.callAppropriateSystemMethod (system, "SaveScenario", scenarioName);
	}

	public void DisplaySavingPanel(TMPro.TMP_InputField scenarName)
	{
		MainLoop.callAppropriateSystemMethod (system, "DisplaySavingPanel", scenarName);
	}

	public void ShowBriefingOverride()
	{
		MainLoop.callAppropriateSystemMethod (system, "ShowBriefingOverride", null);
	}

	public void TestLevel(DataLevelBehaviour dlb)
	{
		MainLoop.callAppropriateSystemMethod (system, "TestLevel", dlb);
	}

}
