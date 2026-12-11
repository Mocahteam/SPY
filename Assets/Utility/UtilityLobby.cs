using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using UnityEngine;

public static class UtilityLobby
{
	public static string testFromScenarioEditor = "testFromScenarioEditor";
	public static string testFromLevelEditor = "testFromLevelEditor";
	public static string testFromUrl = "testFromUrl";
	public static string editingScenario = "editingScenario";

	public static void LoadLevelOrScenario(GameData gameData, string uri, string xmlContent)
	{
		XmlDocument doc = new XmlDocument();
		doc.LoadXml(xmlContent);
		Utility.removeComments(doc);
		// a valid level must have only one tag "level" and no tag "scenario"
		if (doc.GetElementsByTagName("level").Count == 1 && doc.GetElementsByTagName("scenario").Count == 0)
			gameData.levels[new Uri(uri).AbsoluteUri] = doc.GetElementsByTagName("level")[0];
		// a valid scenario must have only one tag "scenario"
		else if (doc.GetElementsByTagName("scenario").Count == 1)
			updateScenarioContent(gameData, uri, doc);
		else
			throw new Exception("\"" + uri + "\"" + Utility.GetLocalizedString("XmlNotValid"));
	}

	public static void updateScenarioContent(GameData gameData, string uri, XmlDocument doc)
	{
		WebGlScenario scenario = new WebGlScenario();
		scenario.key = Path.GetFileNameWithoutExtension(uri);
		XmlNode xmlScenario = doc.GetElementsByTagName("scenario")[0];
		if (xmlScenario.Attributes.GetNamedItem("name") != null)
			scenario.name = xmlScenario.Attributes.GetNamedItem("name").Value;
		else
			scenario.name = scenario.key;
		if (xmlScenario.Attributes.GetNamedItem("desc") != null)
			scenario.description = xmlScenario.Attributes.GetNamedItem("desc").Value;
		else
			scenario.description = "";
		scenario.levels = new List<DataLevel>();
		foreach (XmlNode child in doc.GetElementsByTagName("scenario")[0])
			if (child.Name.Equals("level"))
			{
				DataLevel dl = new DataLevel();
				// get src
				if (Application.platform == RuntimePlatform.WebGLPlayer)
					dl.filePath = new Uri(Application.streamingAssetsPath + "/" + (child.Attributes.GetNamedItem("src").Value)).AbsoluteUri;
				else {
					if (File.Exists(new Uri(Application.persistentDataPath + "/" + (child.Attributes.GetNamedItem("src").Value)).AbsolutePath))
						dl.filePath = new Uri(Application.persistentDataPath + "/" + (child.Attributes.GetNamedItem("src").Value)).AbsoluteUri;
					else if (File.Exists(new Uri(Application.streamingAssetsPath + "/" + (child.Attributes.GetNamedItem("src").Value)).AbsolutePath))
						dl.filePath = new Uri(Application.streamingAssetsPath + "/" + (child.Attributes.GetNamedItem("src").Value)).AbsoluteUri;
					else
						continue;
				}

				// get name
				if (child.Attributes.GetNamedItem("name") != null)
					dl.missionName = child.Attributes.GetNamedItem("name").Value;
				else
					// if not def, use file name
					dl.missionName = Path.GetFileNameWithoutExtension(dl.filePath);

				// load overrided dialogs
				foreach (XmlNode subChild in child.ChildNodes)
					if (subChild.Name.Equals("dialogs"))
					{
						dl.overridedDialogs = new List<Dialog>();
						Utility.readXMLDialogs(subChild, dl.overridedDialogs);
						break;
					}

				scenario.levels.Add(dl);
			}
		gameData.scenarios[scenario.key] = scenario;
	}
}