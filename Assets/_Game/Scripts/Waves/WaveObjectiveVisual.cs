using UnityEngine;

/// <summary>Opaque, collider-free low-poly event props: one mesh and one palette material each.</summary>
internal static class WaveObjectiveVisual
{
    private enum Paint { Dark, Steel, Light, Accent, Bright, Skin, Visor, Mark }

    public static GameObject Courier(Vector3 position, Vector3 toward)
    {
        var root = Root("CourierObjective", position);
        Vector3 direction = toward - root.transform.position;
        direction.y = 0f;
        if (direction.sqrMagnitude > .01f) root.transform.rotation = Quaternion.LookRotation(direction);

        var mesh = new LowPolyPaletteMesh(8);
        void Part(float x, float y, float z, float w, float h, float d, Paint paint, float taper = 1f) =>
            mesh.Box(new Vector3(x, y, z), new Vector3(w, h, d), (int)paint, taper);

        // Squat cubic courier with boots, helmet and a clearly visible insulated delivery pack.
        foreach (float side in new[] { -1f, 1f })
        {
            Part(side * .19f, .12f, .08f, .30f, .24f, .43f, Paint.Dark);
            Part(side * .19f, .34f, 0f, .27f, .30f, .30f, Paint.Steel);
            Part(side * .44f, .75f, .02f, .22f, .45f, .29f, Paint.Accent, .88f);
            Part(side * .44f, .50f, .04f, .19f, .16f, .22f, Paint.Dark);
        }
        Part(0, .68f, 0, .65f, .52f, .46f, Paint.Accent, .90f);
        Part(0, .44f, 0, .67f, .10f, .49f, Paint.Dark);
        Part(0, 1.13f, .03f, .61f, .48f, .52f, Paint.Light, .90f);
        Part(0, 1.09f, .29f, .48f, .21f, .05f, Paint.Visor);
        Part(0, 1.37f, .01f, .65f, .10f, .57f, Paint.Accent, .84f);
        Part(0, .77f, -.34f, .76f, .56f, .40f, Paint.Dark, .93f);
        Part(0, .79f, -.55f, .64f, .42f, .08f, Paint.Bright);
        Part(0, 1.05f, -.34f, .72f, .12f, .43f, Paint.Bright, .92f);
        Part(0, 1.16f, -.34f, .32f, .11f, .11f, Paint.Dark);
        Part(0, 1.14f, -.34f, .48f, .07f, .09f, Paint.Dark);
        foreach (float side in new[] { -1f, 1f })
        {
            Part(side * .23f, .77f, .24f, .09f, .38f, .04f, Paint.Dark);
            Part(side * .24f, 1.115f, -.34f, .075f, .027f, .36f, Paint.Mark);
        }
        Attach(root, mesh, new[] { 0x293F43, 0x526D70, 0xC6D9C7, 0x54AA91, 0xEDBF65, 0xD6B18C, 0x274750, 0xFFF0BD });
        return root;
    }

    public static GameObject Cache(Vector3 position, bool guarded)
    {
        var root = Root(guarded ? "ProtectedCache" : "RewardCache", position);
        root.transform.rotation = Quaternion.Euler(0, -18, 0);
        var mesh = new LowPolyPaletteMesh(8);
        void Part(float x, float y, float z, float w, float h, float d, Paint paint, float taper = 1f) =>
            mesh.Box(new Vector3(x, y, z), new Vector3(w, h, d), (int)paint, taper);

        // Reinforced field supply chest. Its lid, bands, corner hardware and latch
        // are all visible from the game's elevated camera.
        Part(0, .10f, 0, 1.20f, .18f, .87f, Paint.Dark, .94f);
        Part(0, .34f, 0, 1.19f, .43f, .84f, Paint.Accent);
        Part(0, .55f, 0, 1.26f, .10f, .92f, Paint.Dark);
        Part(0, .67f, 0, 1.31f, .17f, .96f, Paint.Bright, .87f);
        Part(0, .77f, 0, 1.12f, .07f, .78f, Paint.Accent, .95f);
        foreach (float side in new[] { -1f, 1f })
        {
            Part(side * .43f, .36f, 0, .13f, .48f, .88f, Paint.Steel);
            Part(side * .43f, .77f, 0, .14f, .12f, .91f, Paint.Steel, .92f);
            Part(side * .57f, .19f, 0, .13f, .17f, .93f, Paint.Dark);
            Part(side * .58f, .38f, 0, .07f, .13f, .36f, Paint.Light);
        }
        Part(0, .49f, .46f, .26f, .29f, .09f, Paint.Dark);
        Part(0, .51f, .51f, .18f, .16f, .08f, Paint.Light);
        Part(0, .51f, .56f, .06f, .08f, .02f, Paint.Visor);
        Part(0, .82f, 0, .37f, .035f, .35f, Paint.Mark);
        Part(0, .843f, 0, .09f, .03f, .27f, Paint.Dark);
        Part(0, .843f, 0, .27f, .03f, .09f, Paint.Dark);
        Attach(root, mesh, new[] { 0x394044, 0x636E70, 0xE8DEC4, guarded ? 0x9F5840 : 0xC48B3B,
            guarded ? 0xD79653 : 0xE4B65E, 0xF0D9AC, 0x3F484A, 0xF4E9C7 });
        return root;
    }

    private static GameObject Root(string name, Vector3 position)
    {
        var root = new GameObject(name);
        root.transform.position = new Vector3(position.x, .02f, position.z);
        return root;
    }

    public static float HorizontalDistanceSquared(Vector3 a, Vector3 b)
    {
        Vector3 delta = a - b;
        delta.y = 0;
        return delta.sqrMagnitude;
    }

    private static void Attach(GameObject root, LowPolyPaletteMesh builder, int[] colors)
    {
        Material material = LowPolyPaletteMesh.CreateMaterial(root.name + " palette", colors.Length, out Texture2D palette);
        if (material == null) return;
        for (int i = 0; i < colors.Length; i++)
        {
            int rgb = colors[i];
            palette.SetPixel(i, 0, new Color32((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb, 255));
        }
        palette.Apply(false, true);
        Mesh mesh = builder.Build(root.name + " low-poly model");
        root.AddComponent<MeshFilter>().sharedMesh = mesh;
        root.AddComponent<MeshRenderer>().sharedMaterial = material;
        root.AddComponent<ObjectiveMarkerMaterialCleanup>().Initialize(material, mesh, palette);
    }
}
