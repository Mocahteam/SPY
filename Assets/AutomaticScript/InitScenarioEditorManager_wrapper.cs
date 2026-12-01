using UnityEngine;
using FYFY;

public class InitScenarioEditorManager_wrapper : BaseWrapper
{
	public UnityEngine.UI.Image miniView;
	private void Start()
	{
		this.hideFlags = HideFlags.NotEditable;
		MainLoop.initAppropriateSystemField (system, "miniView", miniView);
	}

	public void ReloadEditor()
	{
		MainLoop.callAppropriateSystemMethod (system, "ReloadEditor", null);
	}

	public void ReturnToLobby()
	{
		MainLoop.callAppropriateSystemMethod (system, "ReturnToLobby", null);
	}

}
