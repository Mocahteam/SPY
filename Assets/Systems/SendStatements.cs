using DIG.GBLXAPI.Internal;
using FYFY;
using Newtonsoft.Json;
using System.Collections;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Networking;

public class SendStatements : FSystem {

    private readonly Family f_actionForLRS = FamilyManager.getFamily(new AllOfComponents(typeof(ActionPerformedForLRS)));
    private readonly Family f_saveProgression = FamilyManager.getFamily(new AllOfComponents(typeof(SendUserData)));

    public static SendStatements instance;

    public CurrentSettingsValues currentSettingsValues;

    private LrsRemoteQueue statementQueue;
    private GameData gameData;
    private UserData userData;
    private string experimentationId = "";

    [DllImport("__Internal")]
    private static extern string GetExperimentationId(); // call javascript

    public SendStatements()
    {
        instance = this;
    }
	
	protected override void onStart()
    {
        GameObject gd = GameObject.Find("GameData");
        if (gd != null)
        {
            gameData = gd.GetComponent<GameData>();
            userData = gd.GetComponent<UserData>();
        }
        else
            Pause = true; // if no GameData we lock this system

        GameObject GBLXAPI = GameObject.Find("GBLXAPI");
        if (GBLXAPI != null)
            statementQueue = GBLXAPI.GetComponent<LrsRemoteQueue>();
        else
            statementQueue = null;

        f_saveProgression.addEntryCallback(SaveUserData);

        if (Application.platform == RuntimePlatform.WebGLPlayer)
            experimentationId = GetExperimentationId();
    }

    // Use to process your families.
    protected override void onProcess(int familiesUpdateCount) {
        if (gameData.sendStatementEnabled && GBL_Interface.playerName != "")
        {
            // Do not use callbacks because in case in the same frame actions are removed on a GO and another component is added in another system, family will not trigger again callback because component will not be processed
            foreach (GameObject go in f_actionForLRS)
            {
                ActionPerformedForLRS[] listAP = go.GetComponents<ActionPerformedForLRS>();
                int nb = listAP.Length;
                ActionPerformedForLRS ap;
                if (!this.Pause)
                {
                    for (int i = 0; i < nb; i++)
                    {
                        ap = listAP[i];

                        //If no result info filled
                        if (!ap.result)
                        {
                            GBL_Interface.SendStatement(ap.verb, ap.objectType, ap.activityExtensions, experimentationId);
                        }
                        else
                        {
                            bool? completed = null, success = null;

                            if (ap.completed > 0)
                                completed = true;
                            else if (ap.completed < 0)
                                completed = false;

                            if (ap.success > 0)
                                success = true;
                            else if (ap.success < 0)
                                success = false;

                            GBL_Interface.SendStatementWithResult(ap.verb, ap.objectType, ap.activityExtensions, experimentationId, ap.resultExtensions, completed, success, ap.response, ap.score, ap.duration);
                        }
                    }
                }
                for (int i = nb - 1; i > -1; i--)
                {
                    GameObjectManager.removeComponent(listAP[i]);
                }
            }
        }
    }

    private void SaveUserData (GameObject go)
    {
        if (gameData.sendStatementEnabled && GBL_Interface.playerName != "") // save only if we know the player
        {
            MainLoop.instance.StartCoroutine(PostUserData(GBL_Interface.playerName, userData.birthYear, userData.isTeacher, JsonConvert.SerializeObject(userData.progression), JsonConvert.SerializeObject(userData.highScore), userData.currentScenario, userData.levelToContinue, JsonUtility.ToJson(currentSettingsValues.values), JsonConvert.SerializeObject(userData.unlockedAvatars), userData.avatarSelected));
            foreach (SendUserData sp in go.GetComponents<SendUserData>())
                GameObjectManager.removeComponent(sp);
            if (statementQueue != null)
                statementQueue.flushQueuedStatements(false);
        }
    }

    private IEnumerator PostUserData(string idSession, string year, bool isTeacher, string progression, string highScore, string currentScenario, int levelToContinue, string settings, string unlockedAvatars, int avatarSelected)
    {
        progression = progression == "null" ? "{}" : progression;
        highScore = highScore == "null" ? "{}" : highScore;
        unlockedAvatars = unlockedAvatars == "null" ? "[]" : unlockedAvatars;
        //Debug.Log("{\"idSession\":\"" + idSession + "\",\"birthYear\":\"" + year + "\",\"isTeacher\":" + (isTeacher ? 1 : 0) + ",\"progression\":" + progression + ",\"highScore\":" + highScore + ",\"currentScenario\":\"" + currentScenario + "\",\"levelToContinue\":" + levelToContinue + ",\"settings\":" + settings + ",\"unlockedAvatars\":" + unlockedAvatars + ",\"avatarSelected\":" + avatarSelected + "}");
        using (UnityWebRequest www = UnityWebRequest.PostWwwForm("https://spy.lip6.fr/ServerREST_LIP6/index_new_v2.php", "{\"idSession\":\"" + idSession + "\",\"birthYear\":\"" + year + "\",\"isTeacher\":" + (isTeacher ? 1 : 0) + ",\"progression\":" + progression + ",\"highScore\":" + highScore + ",\"currentScenario\":\"" + currentScenario + "\",\"levelToContinue\":" + levelToContinue + ",\"settings\":" + settings + ",\"unlockedAvatars\":" + unlockedAvatars + ",\"avatarSelected\":" + avatarSelected + "}"))
        {
            yield return www.SendWebRequest();

            if (www.result != UnityWebRequest.Result.Success)
                Debug.LogWarning(www.error + " " + www.downloadHandler.text);
        }
    }
}