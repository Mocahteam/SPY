using UnityEngine;
using System.Collections.Generic;
using FYFY;

public class ObstableTransparencySystem : FSystem
{
    [Header("Références")]
    public Camera playerCamera;

    [Header("Paramètres")]
    public LayerMask wallLayerMask = -1; // Layers considérés comme des murs (voir Inspector, default -1 <=> Everything)
    public float alphaRatio = 0.7f; // Niveau d'opacité (1 = invisible, 0 = opaque)
    public float fadeSpeed = 5f; // Vitesse de transition

    private readonly Family f_agents = FamilyManager.getFamily(new AnyOfTags("Drone", "Player"));

    private List<Renderer> currentTransparentWalls = new List<Renderer>();

    public static ObstableTransparencySystem instance;


    public ObstableTransparencySystem()
    {
        instance = this;
    }

    // Use to process your families.
    protected override void onProcess(int familiesUpdateCount)
    {
        if (playerCamera == null) return;

        CheckWallObstruction();
    }

    private void CheckWallObstruction()
    {
        // Liste des obstacles qui doivent être transparents
        List<Renderer> wallsToMakeTransparent = new List<Renderer>();

        foreach (GameObject agent in f_agents)
        {
            // Direction de la caméra vers la cible
            Vector3 direction = agent.transform.position - playerCamera.transform.position;
            float distance = direction.magnitude;

            // Raycast pour détecter les obstacles
            RaycastHit[] hits = Physics.RaycastAll(playerCamera.transform.position, direction.normalized, distance, wallLayerMask);

            foreach (RaycastHit hit in hits)
            {
                Renderer renderer = hit.collider.GetComponent<Renderer>();
                if (renderer != null && !wallsToMakeTransparent.Contains(renderer))
                    wallsToMakeTransparent.Add(renderer);
            }
        }

        // Rendre les murs transparents
        foreach (Renderer wall in wallsToMakeTransparent)
            MakeWallTransparent(wall);

        // Restaurer l'opacité des murs qui ne sont plus obstrués
        List<Renderer> wallsToRestore = new List<Renderer>();
        foreach (Renderer wall in currentTransparentWalls)
            if (!wallsToMakeTransparent.Contains(wall))
                wallsToRestore.Add(wall);

        foreach (Renderer wall in wallsToRestore)
            RestoreWallOpacity(wall);
    }

    private void MakeWallTransparent(Renderer wallRenderer)
    {
        if (currentTransparentWalls.Contains(wallRenderer)) return;
        currentTransparentWalls.Add(wallRenderer);
        StartFade(wallRenderer, toTransparent: true);
    }

    private void RestoreWallOpacity(Renderer wallRenderer)
    {
        if (!currentTransparentWalls.Contains(wallRenderer)) return;
        currentTransparentWalls.Remove(wallRenderer);
        StartFade(wallRenderer, toTransparent: false);
    }

    private void StartFade(Renderer wallRenderer, bool toTransparent)
    {
        WallMaterials wm = wallRenderer.GetComponent<WallMaterials>();
        if (wm == null) return;

        // Interruption ciblée de l'éventuel fondu en cours. 
        if (wm.runningFade != null)
            wm.StopCoroutine(wm.runningFade);

        wm.runningFade = wm.StartCoroutine(Fade(wallRenderer, wm, toTransparent));
    }

    private System.Collections.IEnumerator Fade(Renderer wallRenderer, WallMaterials wm, bool toTransparent)
    {
        Material[] fade = wm.GetFadeInstances();

        // sharedMaterials plutôt que materials : on gère nous-mêmes les
        // instances, on ne veut pas qu'Unity en clone d'autres dans notre dos.
        wallRenderer.sharedMaterials = fade;

        // On repart de l'alpha réellement affiché, et non d'une valeur fixe.
        // Un fondu interrompu à mi-course reprend donc là où il en était,
        // au lieu de produire le saut visuel de la version précédente.
        float alpha = fade[0].color.a;
        float target = toTransparent ? 1f - alphaRatio : 1f;
        float step = fadeSpeed * alphaRatio;   // même vitesse qu'avant

        while (alpha != target)
        {
            alpha = Mathf.MoveTowards(alpha, target, Time.deltaTime * step);
            Color c = new Color(1f, 1f, 1f, alpha);
            for (int i = 0; i < fade.Length; i++)
                fade[i].color = c;
            yield return null;
        }

        // Une fois totalement opaque, on rebascule sur les matériaux sources :
        // shader opaque, donc moins coûteux à rendre que le shader fade.
        if (!toTransparent)
            wallRenderer.sharedMaterials = wm.GetOpaqueSources();

        wm.runningFade = null;
    }
}