using UnityEngine;

public class ObjectiveMarkerMaterialCleanup : MonoBehaviour
{
    private Material runtimeMaterial;
    private Mesh runtimeMesh;
    private Texture2D runtimePalette;

    public void Initialize(Material material, Mesh mesh, Texture2D palette)
    {
        runtimeMaterial = material;
        runtimeMesh = mesh;
        runtimePalette = palette;
    }

    private void OnDestroy()
    {
        if (runtimeMaterial != null)
            Destroy(runtimeMaterial);
        if (runtimeMesh != null)
            Destroy(runtimeMesh);
        if (runtimePalette != null)
            Destroy(runtimePalette);
    }
}
