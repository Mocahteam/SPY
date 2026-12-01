using UnityEngine;

public class WallMaterials : MonoBehaviour
{
    // Matériaux sources, assignés dans l'inspecteur / par LevelGenerator.
    // Ce sont des assets du projet : ne jamais les modifier ni les détruire.
    public Material topBottomOpaque;
    public Material sideOpaque;
    public Material topBottomFade;
    public Material sideFade;

    // Coroutine de fondu en cours sur ce mur, pour pouvoir l'interrompre
    // précisément (plutôt qu'un StopAllCoroutines qui tuerait aussi
    // d'éventuelles autres coroutines portées par ce composant).
    [HideInInspector] public Coroutine runningFade;

    // Copies modifiables, instanciées UNE SEULE FOIS par mur et réutilisées
    // à chaque fondu. 
    private Material[] fadeInstances;
    private Material[] opaqueSources;

    /// <summary>Ordre aligné sur les sous-maillages du renderer : [0] côtés, [1] dessus/dessous.</summary>
    public Material[] GetFadeInstances()
    {
        if (fadeInstances == null)
        {
            fadeInstances = new Material[]
            {
                new Material(sideFade)      { color = Color.white },
                new Material(topBottomFade) { color = Color.white }
            };
        }
        return fadeInstances;
    }

    public Material[] GetOpaqueSources()
    {
        if (opaqueSources == null)
            opaqueSources = new Material[] { sideOpaque, topBottomOpaque };
        return opaqueSources;
    }

    // Unity ne détruit pas automatiquement les Material créés par code,
    // même quand le GameObject qui les utilise disparaît. C'est ici que
    // se libère la mémoire quand le niveau est déchargé ou rejoué.
    private void OnDestroy()
    {
        if (fadeInstances == null) return;
        foreach (Material m in fadeInstances)
            if (m != null) Destroy(m);
        fadeInstances = null;
    }
}
