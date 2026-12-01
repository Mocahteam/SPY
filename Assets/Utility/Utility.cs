using FYFY;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Xml;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Localization.Settings;
using UnityEngine.Networking;
using UnityEngine.UI;
using System.Web;

public static class Utility
{
	public class JavaScriptData
	{
		public string name;
		public string content;
	}

	public static void removeComments(XmlNode node)
	{
		for (int i = node.ChildNodes.Count - 1; i >= 0; i--)
		{
			XmlNode child = node.ChildNodes[i];
			if (child.NodeType == XmlNodeType.Comment)
				node.RemoveChild(child);
			else
				removeComments(child);
		}
	}

	public static void readXMLDialogs(XmlNode dialogs, List<Dialog> target)
	{
		foreach (XmlNode dialogXML in dialogs.ChildNodes)
		{
			Dialog dialog = new Dialog();
			if (dialogXML.Attributes.GetNamedItem("text") != null)
				dialog.text = dialogXML.Attributes.GetNamedItem("text").Value;
			if (dialogXML.Attributes.GetNamedItem("img") != null)
				dialog.img = HttpUtility.UrlDecode(dialogXML.Attributes.GetNamedItem("img").Value);
			if (dialogXML.Attributes.GetNamedItem("imgDesc") != null)
				dialog.imgDesc = dialogXML.Attributes.GetNamedItem("imgDesc").Value;
			if (dialogXML.Attributes.GetNamedItem("imgHeight") != null)
				dialog.imgHeight = float.Parse(dialogXML.Attributes.GetNamedItem("imgHeight").Value);
			if (dialogXML.Attributes.GetNamedItem("camX") != null)
				dialog.camX = int.Parse(dialogXML.Attributes.GetNamedItem("camX").Value);
			if (dialogXML.Attributes.GetNamedItem("camY") != null)
				dialog.camY = int.Parse(dialogXML.Attributes.GetNamedItem("camY").Value);
			if (dialogXML.Attributes.GetNamedItem("sound") != null)
				dialog.sound = HttpUtility.UrlDecode(dialogXML.Attributes.GetNamedItem("sound").Value);
			if (dialogXML.Attributes.GetNamedItem("video") != null)
				dialog.video = HttpUtility.UrlDecode(dialogXML.Attributes.GetNamedItem("video").Value); 
			if (dialogXML.Attributes.GetNamedItem("videoHeight") != null)
				dialog.videoHeight = float.Parse(dialogXML.Attributes.GetNamedItem("videoHeight").Value);
            if (dialogXML.Attributes.GetNamedItem("highlight") != null)
                dialog.highlight = dialogXML.Attributes.GetNamedItem("highlight").Value;
            if (dialogXML.Attributes.GetNamedItem("enableInteraction") != null)
				dialog.enableInteraction = int.Parse(dialogXML.Attributes.GetNamedItem("enableInteraction").Value) == 1;
			if (dialogXML.Attributes.GetNamedItem("briefingType") != null)
				dialog.briefingType = int.Parse(dialogXML.Attributes.GetNamedItem("briefingType").Value);
			target.Add(dialog);
		}
	}

	// used for localization process to integrate inside expression some data
	public static string getFormatedText(string expression, params object[] data)
	{
		for (int i = 0; i < data.Length; i++)
			expression = expression.Replace("#" + i + "#", data[i].ToString());
		return expression;
	}

	public static string extractLocale(string content)
	{
		if (content == null) return "";
		string localKey = LocalizationSettings.Instance.GetSelectedLocale().Identifier.Code;
		if (content.Contains("[" + localKey + "]") && content.Contains("[/" + localKey + "]"))
		{
			int start = content.IndexOf("[" + localKey + "]") + localKey.Length + 2;
			int length = content.IndexOf("[/" + localKey + "]") - start;
			return content.Substring(start, length);
		}
		else
			return content;
	}

	public static string extractFileName(string uri)
	{
		if (uri.Contains(new Uri(Application.persistentDataPath + "/").AbsoluteUri))
			return uri.Replace(new Uri(Application.persistentDataPath + "/").AbsoluteUri, "");
		else if (uri.Contains(new Uri(Application.streamingAssetsPath + "/").AbsoluteUri))
			return uri.Replace(new Uri(Application.streamingAssetsPath + "/").AbsoluteUri, "");
		else
			return uri;
	}

	public static IEnumerator delayGOSelection(GameObject go, int nbYield = 1)
	{
		for (int i = 0; i < nbYield; i++)
			yield return null;
		if (go.GetComponent<TMP_InputField>() != null)
			go.GetComponent<TMP_InputField>().ActivateInputField();
		else
			EventSystem.current.SetSelectedGameObject(go);
	}

	public static bool inputFieldSelected()
	{
		return EventSystem.current.currentSelectedGameObject != null && EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>() != null && EventSystem.current.currentSelectedGameObject.GetComponent<TMP_InputField>().isFocused;
	}

    private static int requestTextureGeneration = 0;
    public static IEnumerator GetTextureWebRequest(string uri, Image target)
	{
		int myGeneration = ++requestTextureGeneration;
        // effacer la texture precedente
        ReleaseTexture(target);
		// Faire la requette pour récupérer la nouvelle
		using (UnityWebRequest www = UnityWebRequestTexture.GetTexture(uri, true))
		{
			yield return www.SendWebRequest();

			if (www.result != UnityWebRequest.Result.Success)
			{
				Debug.Log(uri + " " + www.error);
            }
			else
			{
				Texture2D tex2D = DownloadHandlerTexture.GetContent(www);
				if (tex2D != null)
				{
					if (myGeneration != requestTextureGeneration) // Si une requête plus récente est partie entre-temps : on jette cette texture
                        UnityEngine.Object.Destroy(tex2D);
                    else // Sinon on l'affiche
                        setTexture(tex2D, target);
				}
			}
		}
	}

	private static void setTexture(Texture2D tex2D, Image target)
	{
		int width = tex2D.width;
		int height = tex2D.height;
		RectTransform targetTransform = target.transform as RectTransform;
		if (targetTransform.rect.width != 0 && targetTransform.rect.width < width)
        {
			width = (int)targetTransform.rect.width;
			height = width * tex2D.height / tex2D.width;
		}
		if (targetTransform.rect.height != 0 && targetTransform.rect.height < height)
		{
			height = (int)targetTransform.rect.height;
			width = height * tex2D.width / tex2D.height;
		}

		target.gameObject.SetActive(true);
		target.sprite = Sprite.Create(tex2D, new Rect(0, 0, tex2D.width, tex2D.height), new Vector2(0, 0), 100.0f);
		// On ajoute un LayoutElement que s'il n'y en a pas, sinon on laisse la config telle qu'elle a été configurée dans l'éditeur
		LayoutElement layout = target.GetComponent<LayoutElement>();
		if (layout == null)
			GameObjectManager.addComponent<LayoutElement>(target.gameObject, new { preferredWidth = width, preferredHeight = height});
		target.preserveAspect = true;
	}
    public static void ReleaseTexture(Image target)
    {
        target.gameObject.SetActive(false);
        Sprite old = target.sprite;
        target.sprite = null;
        if (old == null) return;
        Texture2D tex = old.texture;
        UnityEngine.Object.Destroy(old);                 // le sprite d'abord
        if (tex != null) UnityEngine.Object.Destroy(tex);
    }

    public static string GetLocalizedString(string key)
	{
		return LocalizationSettings.StringDatabase.GetLocalizedString("StringLocalization", key);
    }
}