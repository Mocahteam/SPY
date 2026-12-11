using FYFY;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

/// <summary>
/// Onglet « Compétences » de l'éditeur de missions.
///
/// L'évaluation est déléguée au service web (CompetencyProvider.Analyse) : la mission
/// est en cours d'écriture, donc inconnue du serveur, et c'est exactement le
/// cas que l'API traite — une mission, un référentiel, sur action explicite
/// de l'utilisateur.
///
///   1. L'appel étant asynchrone, l'affichage est scindé : CheckSkills()
///      lance la requête, DisplaySkills() construit la liste au retour.
///
///   2. Un service injoignable est signalé comme tel. Afficher une liste
///      vide se lirait « aucune compétence identifiée », ce qui est un
///      contresens quand on n'a simplement pas pu demander.
/// </summary>
public class CompetenciesChecker : FSystem
{
    private readonly Family f_competencies = FamilyManager.getFamily(new AllOfComponents(typeof(Competency)));

    public Transform skillsInvolvedContent;
    public Transform skillsIgnoredContent;
    public GameObject SkillPrefab;

    public CurrentSettingsValues cs;

    // L'instance
    public static CompetenciesChecker instance;


    public CompetenciesChecker()
    {
        instance = this;
    }

    protected override void onStart()
    {
        Pause = true;
    }

    // see Skills tab button in MissionEditor
    public void CheckSkills()
    {
        ClearSkillLists();

        // Une seule construction du XML : il ne dépend pas de la compétence
        // examinée.
        string exportXML = SaveFileSystem.instance.BuildLevelContent();

        // L'API désigne le référentiel par son nom, l'interface par son
        // index : on prend le nom sur n'importe quelle compétence du
        // référentiel courant.
        string referentialName = null;
        foreach (GameObject comp in f_competencies)
        {
            Competency competency = comp.GetComponent<Competency>();
            if (competency.referentialId == cs.values.currentSkillsRepository)
            {
                referentialName = competency.referentialName;
                break;
            }
        }

        if (referentialName == null)
        {
            ShowPlaceholder("NoSkills", Utility.GetLocalizedString("NoSkillsIdentified"));
            return;
        }

        MainLoop.instance.StartCoroutine(
            CompetencyProvider.Analyse(exportXML, referentialName, DisplaySkills));
    }

    /// <summary>
    /// Construit les deux listes à partir des clés renvoyées par le serveur.
    /// </summary>
    /// <param name="matchedKeys">null si le service n'a pas répondu</param>
    private void DisplaySkills(HashSet<string> matchedKeys)
    {
        if (matchedKeys == null)
        {
            ShowPlaceholder("SkillsUnavailable", Utility.GetLocalizedString("SkillsServiceUnavailable"));
            return;
        }

        foreach (GameObject comp in f_competencies)
        {
            Competency competency = comp.GetComponent<Competency>();
            if (competency.referentialId != cs.values.currentSkillsRepository || competency.rule == "")
                continue;

            // On instancie la compétence
            GameObject skill = UnityEngine.Object.Instantiate(SkillPrefab);
            skill.name = competency.name;
            skill.GetComponent<TMP_Text>().text = Utility.extractLocale(competency.id);
            skill.GetComponent<TooltipContent>().text = Utility.extractLocale(competency.description);

            // CompetenciesLoader pose rawComp.key dans le nom du GameObject
            // (competency.name) ; c'est la clé que renvoie l'API.
            if (matchedKeys.Contains(competency.name))
                skill.transform.SetParent(skillsInvolvedContent, false);
            else
                skill.transform.SetParent(skillsIgnoredContent, false);

            GameObjectManager.bind(skill);
        }

        if (skillsInvolvedContent.childCount == 0)
            ShowPlaceholder("NoSkills", Utility.GetLocalizedString("NoSkillsIdentified"));
    }

    private void ClearSkillLists()
    {
        ClearContent(skillsInvolvedContent);
        ClearContent(skillsIgnoredContent);
    }

    private void ClearContent(Transform content)
    {
        for (int i = content.childCount - 1; i >= 0; i--)
        {
            Transform child = content.GetChild(i);
            GameObjectManager.unbind(child.gameObject);
            child.SetParent(null);
            GameObject.Destroy(child.gameObject);
        }
    }

    /// <summary>Ligne unique affichée dans la colonne « impliquées ».</summary>
    private void ShowPlaceholder(string name, string text)
    {
        GameObject skill = UnityEngine.Object.Instantiate(SkillPrefab, skillsInvolvedContent);
        skill.name = name;
        Object.Destroy(skill.GetComponent<TooltipContent>());
        skill.GetComponent<TMP_Text>().text = text;
        GameObjectManager.bind(skill);
    }
}
