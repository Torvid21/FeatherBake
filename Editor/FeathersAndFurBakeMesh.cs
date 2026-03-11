using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;

// Overview
// I extract the feathers by running a modified version of the 'cards' pass that writes its output to a set of Render-textures.
// These are then read-back to the CPU and used to generate the baked mesh.
// Barycentric coordiantes are also extracted to correctly apply skinning and blend-shapes.

// All the code here is MIT or public domain, whichever you prefer! <3

public class ExportFBXWindow : EditorWindow
{
    AddRequest addRequest;
    public GameObject ExportFBXObject;
    private SerializedObject serializedObject;
    [MenuItem("Tools/Torvid/Export FBX", false, 10000)]
    public static void OpenWindow()
    {
        ExportFBXWindow window = GetWindow<ExportFBXWindow>("FeathersAndFur Bake Mesh");
        window.minSize = new Vector2(442, 223);
        window.maxSize = new Vector2(1000, 700);
        window.Show();
    }

    string Export(GameObject go, string path)
    {
        // lmao reflection
        var asm = System.Reflection.Assembly.Load("Unity.Formats.Fbx.Editor");
        var exporter = asm.GetType("UnityEditor.Formats.Fbx.Exporter.ModelExporter");
        var optionsType = asm.GetType("UnityEditor.Formats.Fbx.Exporter.ExportModelOptions");
        var formatType = asm.GetType("UnityEditor.Formats.Fbx.Exporter.ExportFormat");

        var options = System.Activator.CreateInstance(optionsType);
        optionsType.GetProperty("ExportFormat").SetValue(options, System.Enum.Parse(formatType, "Binary"));

        var method = exporter.GetMethod("ExportObject", new[] { typeof(string), typeof(UnityEngine.Object), optionsType });
        return (string)method.Invoke(null, new object[] { Path.GetFullPath(path), go, options });
    }

    private void OnEnable()
    {
        serializedObject = new SerializedObject(this);
    }

    private void OnGUI()
    {
        EditorGUILayout.LabelField("FBX Exporter", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Assign a mesh in the scene to export to fbx");
        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(ExportFBXObject)), new GUIContent("Object to export", "Assign the object you wish to export to FBX here."));
        serializedObject.ApplyModifiedProperties();

        bool currentlyAdding = !(addRequest == null || addRequest.IsCompleted);

        bool UnityFbxExporterInstalled = File.Exists("Library/ScriptAssemblies/Unity.Formats.Fbx.Editor.dll");

        GUI.enabled = UnityFbxExporterInstalled;

        if (GUILayout.Button("Export FBX (takes a while)"))
        {
            string fbxPath = EditorUtility.SaveFilePanel("Save file", "", "", "fbx");
            if (fbxPath != "")
                Export(ExportFBXObject, fbxPath);
        }
        GUI.enabled = true;
        if (!UnityFbxExporterInstalled)
        {
            GUILayout.Label("");
            GUILayout.Label("Missing Package", EditorStyles.boldLabel);
            GUILayout.Label("To export to FBX, you need to install the Unity FBX Exporter package.");
            if (currentlyAdding)
                GUI.enabled = false;
            if (GUILayout.Button(currentlyAdding ? "Installing..." : "Install com.unity.formats.fbx"))
            {
                addRequest = Client.Add("com.unity.formats.fbx");
            }
        }
        GUI.enabled = true;
    }
}

public class FeathersAndFurBakeMesh : EditorWindow
{
    private SerializedObject serializedObject;
    //public bool separateCardsMaterial = false;
    //public bool JustCards = false;
    public SkinnedMeshRenderer skinnedMeshRenderer;

    [MenuItem("Tools/Torvid/FeathersAndFur Bake Mesh", false, 10000)]
    public static void OpenWindow()
    {
        FeathersAndFurBakeMesh window = GetWindow<FeathersAndFurBakeMesh>("FeathersAndFur Bake Mesh");
        window.minSize = new Vector2(442, 223);
        window.maxSize = new Vector2(1000, 700);
        window.Show();
    }

    private void OnEnable()
    {
        serializedObject = new SerializedObject(this);
    }

    string feathersShaderNameBaked = "torvid/Feathers and Fur Baked";
    string feathersShaderName = "normalizedcrow/Feathers and Fur";

    bool ClickableInfoBox(string text, MessageType messageType)
    {
        Rect rect = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight * 2f);

        bool hovered = rect.Contains(Event.current.mousePosition);

        bool pressed = hovered &&
                       (Event.current.type == EventType.MouseDown ||
                        Event.current.type == EventType.MouseDrag) &&
                       Event.current.button == 0;

        Repaint();

        EditorGUI.HelpBox(rect, text, messageType);

        if (Event.current.type == EventType.Repaint)
        {
            if (pressed)
                EditorGUI.DrawRect(rect, new Color(0f, 0f, 0f, 0.18f));
            else if (hovered)
                EditorGUI.DrawRect(rect, new Color(1f, 1f, 1f, 0.06f));
        }

        return GUI.Button(rect, GUIContent.none, GUIStyle.none);
    }
    string GetAssetBakedPath(Object obj)
    {
        string path = AssetDatabase.GetAssetPath(obj);
        string filepath = Path.GetDirectoryName(path);
        string filename = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);

        if (filename.EndsWith("_baked"))
            return path;

        return filepath + "\\" + filename + "_baked" + extension;
    }

    string GetNonBakedAssetPath(Object obj)
    {
        string path = AssetDatabase.GetAssetPath(obj);
        string filepath = Path.GetDirectoryName(path);
        string filename = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);

        if (filename.EndsWith("_baked"))
        {
            filename = filename.Substring(0, filename.LastIndexOf("_baked"));
        }
        else
        {
            return path;
        }
        return filepath + "\\" + filename + extension;
    }

    public Mesh mesh;
    public Mesh meshBaked;
    string meshPath;
    string meshPathBaked;
    List<Material> foundMaterials = new List<Material>();
    List<Material> foundMaterialsBaked = new List<Material>();
    List<int> foundMaterialIndxes = new List<int>();
    List<string> foundMaterialPaths = new List<string>();
    List<string> foundMaterialPathsBaked = new List<string>();

    void AssignBaked()
    {
        if (skinnedMeshRenderer)
        {
            skinnedMeshRenderer.sharedMesh = meshBaked;
            for (int i = 0; i < foundMaterialIndxes.Count; i++)
            {
                int idx = foundMaterialIndxes[i];
                Material[] mats = skinnedMeshRenderer.sharedMaterials;
                mats[idx] = foundMaterialsBaked[i];
                skinnedMeshRenderer.sharedMaterials = mats;
            }
        }
    }
    void AssignNonBaked()
    {
        if (skinnedMeshRenderer)
        {
            skinnedMeshRenderer.sharedMesh = mesh;
            for (int i = 0; i < foundMaterialIndxes.Count; i++)
            {
                int idx = foundMaterialIndxes[i];
                Material[] mats = skinnedMeshRenderer.sharedMaterials;
                mats[idx] = foundMaterials[i];
                skinnedMeshRenderer.sharedMaterials = mats;
            }
        }
    }
    // Sorry about the mess here in OnGUI. I am not strong with UI programming >.<
    private void OnGUI()
    {
        EditorGUILayout.LabelField("Bake Cards", EditorStyles.boldLabel);
        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(skinnedMeshRenderer)), new GUIContent("Target Mesh", "The new mesh will be placed next to the one you assign here."));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(mesh)));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(meshBaked)));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(cardMaterials)));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(cardMaterialsBaked)));
        serializedObject.ApplyModifiedProperties();

        bool MeshRendererNotAssigned = skinnedMeshRenderer == null;
        bool NoFeatherMaterials = true;
        bool RendererHasNoMesh = true;
        bool MeshIsInsideFBXError = true;
        foundMaterials = new List<Material>();
        foundMaterialsBaked = new List<Material>();
        foundMaterialIndxes = new List<int>();
        foundMaterialPaths = new List<string>();
        foundMaterialPathsBaked = new List<string>();
        if (skinnedMeshRenderer)
        {
            mesh = skinnedMeshRenderer.sharedMesh;

            if (mesh != null)
            {
                string path = AssetDatabase.GetAssetPath(mesh);
                string filepath = Path.GetDirectoryName(path);
                string filename = Path.GetFileNameWithoutExtension(path);
                string extension = Path.GetExtension(path);
                if (extension != ".asset" && extension != ".mesh" && extension != ".mat")
                {
                    MeshIsInsideFBXError = true;
                    //var color = GUI.color;
                    //GUI.color = Color.red;
                    EditorGUILayout.HelpBox("Mesh is inside an fbx file. It needs to be duplicated outside for the tool to work reliably.", MessageType.Error);
                    //GUI.color = color;
                    if (GUILayout.Button("Duplicate Mesh and swap mesh"))
                    {
                        Mesh newMesh = Instantiate(mesh);
                        string newPath = filepath + "\\" + mesh.name + ".mesh";
                        AssetDatabase.CreateAsset(newMesh, newPath);
                        skinnedMeshRenderer.sharedMesh = newMesh;
                        EditorGUIUtility.PingObject(newMesh);
                    }

                    return;
                }

                string baked = Path.ChangeExtension(path, null) + "_baked" + Path.GetExtension(path);

                RendererHasNoMesh = false;
                meshPath = GetNonBakedAssetPath(mesh);
                meshPathBaked = GetAssetBakedPath(mesh);
                if (File.Exists(meshPath))
                    mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                else
                    mesh = null;

                if (File.Exists(meshPathBaked))
                    meshBaked = AssetDatabase.LoadAssetAtPath<Mesh>(meshPathBaked);
                else
                    meshBaked = null;

                Material[] mats = skinnedMeshRenderer.sharedMaterials;

                //bool MaterialIncorrectShader = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (!mats[i])
                        continue;

                    bool isFeathers = (mats[i].shader.name == feathersShaderNameBaked || mats[i].shader.name == feathersShaderName);
                    if (isFeathers)
                    {
                        foundMaterialIndxes.Add(i);
                        string materialPath = GetNonBakedAssetPath(mats[i]);
                        foundMaterialPaths.Add(materialPath);
                        string materialPathBaked = GetAssetBakedPath(mats[i]);
                        foundMaterialPathsBaked.Add(materialPathBaked);
                        if (File.Exists(materialPath))
                            foundMaterials.Add(AssetDatabase.LoadAssetAtPath<Material>(materialPath));
                        else
                            foundMaterials.Add(null);
                        if (File.Exists(materialPathBaked))
                            foundMaterialsBaked.Add(AssetDatabase.LoadAssetAtPath<Material>(materialPathBaked));
                        else
                            foundMaterialsBaked.Add(null);
                    }
                }
                //cardMaterials = foundMaterials.ToArray();
                //cardMaterialsBaked = foundMaterialsBaked.ToArray();
                //cardMaterialIndexes = foundMaterialIndxes.ToArray();
            }
        }
        NoFeatherMaterials = foundMaterials.Count == 0;

        //GUILayout.Label("Found Meshes: ", EditorStyles.boldLabel);
        //GUILayout.Label(mesh?.name);
        //GUILayout.Label(meshBaked?.name);
        //
        //GUILayout.Label("Found Materials: ", EditorStyles.boldLabel);
        //for (int i = 0; i < foundMaterials.Count; i++)
        //{
        //    GUILayout.Label(foundMaterials[i]?.name);
        //    GUILayout.Label(foundMaterialsBaked[i]?.name);
        //}
        //public Mesh mesh;
        //public Mesh meshBaked;

        bool hasError = MeshRendererNotAssigned || NoFeatherMaterials || RendererHasNoMesh || meshBaked != null || !foundMaterialsBaked.Contains(null);
        GUI.enabled = !hasError;
        if (GUILayout.Button("Bake Cards"))
        {
            EditorUtility.ClearProgressBar();
            Bake(skinnedMeshRenderer);
            EditorUtility.ClearProgressBar();
        }
        GUI.enabled = true;

        // Check how many baked / nonbaked things are assigned on the mesh
        int bakedCount = 0;
        int nonbakedCount = 0;
        if (skinnedMeshRenderer)
        {
            if (mesh && skinnedMeshRenderer.sharedMesh == mesh)
                nonbakedCount++;
            for (int i = 0; i < foundMaterials.Count; i++)
            {
                if (foundMaterials[i] && skinnedMeshRenderer.sharedMaterials.Contains(foundMaterials[i]))
                    nonbakedCount++;
            }
            if (meshBaked && skinnedMeshRenderer.sharedMesh == meshBaked)
                bakedCount++;
            for (int i = 0; i < foundMaterialsBaked.Count; i++)
            {
                if (foundMaterialsBaked[i] && skinnedMeshRenderer.sharedMaterials.Contains(foundMaterialsBaked[i]))
                    bakedCount++;
            }
        }


        // check if all baked/nonbaked things exist
        bool bHasEverythingBaked = true;
        if (meshBaked == null)
            bHasEverythingBaked = false;
        for (int i = 0; i < foundMaterialIndxes.Count; i++)
        {
            if (foundMaterialsBaked[i] == null)
                bHasEverythingBaked = false;
        }
        
        bool bHasEverythingNonBaked = true;
        if (mesh == null)
            bHasEverythingBaked = false;
        for (int i = 0; i < foundMaterialIndxes.Count; i++)
        {
            if (foundMaterials[i] == null)
                bHasEverythingNonBaked = false;
        }

        EditorGUILayout.BeginHorizontal();
        GUI.enabled = nonbakedCount>0 && bHasEverythingBaked;
        if (GUILayout.Button("Assign Baked"))
        {
            AssignBaked();
        }
        GUI.enabled = true;
        GUI.enabled = bakedCount>0 && bHasEverythingNonBaked;
        if (GUILayout.Button("Assign Non-Baked"))
        {
            AssignNonBaked();
        }
        GUI.enabled = true;
        EditorGUILayout.EndHorizontal();

        if (MeshRendererNotAssigned)
        {
            EditorGUILayout.HelpBox("Assign your creature's mesh renderer.", MessageType.Error);
        }
        if (RendererHasNoMesh)
        {
            EditorGUILayout.HelpBox("Your creature's renderer has no mesh.", MessageType.Error);
        }
        if (NoFeatherMaterials)
        {
            EditorGUILayout.HelpBox("Your creature doesn't have any feathers or fur. Make sure it uses " + feathersShaderName + ".", MessageType.Error);
        }


        if (mesh && !meshBaked)
        {
            if (ClickableInfoBox($"Mesh is not baked.", MessageType.Warning))
            {
                EditorGUIUtility.PingObject(mesh);
            }
        }
        for (int i = 0; i < foundMaterialIndxes.Count; i++)
        {
            if (foundMaterials[i] && !foundMaterialsBaked[i])
            {
                if (ClickableInfoBox($"Material {foundMaterials[i]?.name} is not baked.", MessageType.Warning))
                {
                    EditorGUIUtility.PingObject(foundMaterials[i]);
                }
            }
        }

        if (!NoFeatherMaterials)
        {
            string combine = foundMaterials.Count == 1 ? "" : "s";
            if (ClickableInfoBox($"Found {foundMaterials.Count} feather/fur material{combine}.", MessageType.Info))
            {
                Selection.objects = foundMaterials.ToArray();
            }
        }
        EditorGUILayout.HelpBox("If the feathers are the wrong size after baking, try re-opening the scene and baking again.", MessageType.Info);

        bool bakedThingFound = false;
        string extraWarning = "";
        for (int i = 0; i < foundMaterialsBaked.Count; i++)
        {
            if (!foundMaterialsBaked[i])
                continue;
            bakedThingFound = true;
            extraWarning += "already exists: " + foundMaterialPathsBaked[i].Substring(7) + "\n";
            //if (ClickableInfoBox(foundMaterialPathsBaked[i] + " already exists.", MessageType.Error))
            //{
            //    EditorGUIUtility.PingObject(foundMaterialsBaked[i]);
            //}
        }

        if (meshBaked && meshPathBaked != null && meshPathBaked != "")
        {
            bakedThingFound = true;
            extraWarning += "already exists: " + meshPathBaked.Substring(7) + "\n";

            //if (ClickableInfoBox(meshPathBaked + " already exists.", MessageType.Error))
            //{
            //    EditorGUIUtility.PingObject(meshBaked);
            //}
        }
        if (bakedThingFound)
        {
            var color = GUI.color;
            GUI.color = Color.red;
            GUILayout.Label("The tool can't overwrite files. To bake again, Delete baked Mesh and Materials:", EditorStyles.boldLabel);
            GUI.color = color;
            GUILayout.Label(extraWarning);
            if (GUILayout.Button("Delete Baked Mesh and Materials"))
            {
                //if (bHasEverythingNonBaked)
                {
                    AssignNonBaked();
                }

                // Then delete stuff
                for (int i = 0; i < foundMaterialPathsBaked.Count; i++)
                {
                    if (foundMaterialPathsBaked[i] != "")
                        AssetDatabase.DeleteAsset(foundMaterialPathsBaked[i]);
                }
                if (meshPathBaked != "")
                    AssetDatabase.DeleteAsset(meshPathBaked);
            }
        }


        EditorGUI.LabelField(new Rect(new Vector2(2, position.height - 60), new Vector2(100, 100)), "Version 4", EditorStyles.boldLabel);
    }

    RenderTexture[] DrawMesh(Mesh mesh, Material mat, int materialIndex, out int quadCount)
    {
        int sizeX = 1024;
        int sizeY = 1024;
        RenderTexture target0 = new RenderTexture(sizeX, sizeY, 0, RenderTextureFormat.ARGBFloat, 0);
        RenderTexture target1 = new RenderTexture(sizeX, sizeY, 0, RenderTextureFormat.ARGBFloat, 0);
        RenderTexture target2 = new RenderTexture(sizeX, sizeY, 0, RenderTextureFormat.ARGBFloat, 0);
        RenderTexture target3 = new RenderTexture(sizeX, sizeY, 0, RenderTextureFormat.ARGBFloat, 0);
        RenderTexture target4 = new RenderTexture(sizeX, sizeY, 0, RenderTextureFormat.ARGBFloat, 0);
        RenderTexture target5 = new RenderTexture(sizeX, sizeY, 0, RenderTextureFormat.ARGBFloat, 0);
        target0.Create();
        target1.Create();
        target2.Create();
        target3.Create();
        target4.Create();
        target5.Create();
        RenderTexture last = RenderTexture.active;

        var depth = new RenderTexture(sizeX, sizeY, 24, RenderTextureFormat.Depth);
        depth.Create();

        var mrt = new RenderBuffer[6]
        {
            target0.colorBuffer,
            target1.colorBuffer,
            target2.colorBuffer,
            target3.colorBuffer,
            target4.colorBuffer,
            target5.colorBuffer
        };

        Graphics.SetRenderTarget(mrt, depth.depthBuffer);

        GL.Viewport(new Rect(0, 0, sizeX, sizeY));
        GL.Clear(true, true, Color.black);

        Material copy = new Material(mat);

        var counter = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
        counter.SetData(new uint[] { 0 });

        copy.SetBuffer("_GsCounter", counter);
        int pass = copy.FindPass("BakeFeathers");
        copy.SetPass(pass);

        Graphics.SetRandomWriteTarget(7, counter);

        Graphics.DrawMeshNow(mesh, Matrix4x4.identity, materialIndex);

        Graphics.ClearRandomWriteTargets();

        uint[] count = new uint[1];
        counter.GetData(count);
        quadCount = (int)count[0];

        counter.Release();

        Graphics.SetRenderTarget(null);

        RenderTexture.active = last;

        return new RenderTexture[] { target0, target1, target2, target3, target4, target5 };
    }

    Vector4[] ReadTexture(RenderTexture target, int vertexCount)
    {
        var tex = new Texture2D(target.width, target.height, TextureFormat.RGBAFloat, false, true);

        var last = RenderTexture.active;
        RenderTexture.active = target;

        tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0, recalculateMipMaps: false);
        tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);

        RenderTexture.active = last;

        Color[] pixels = tex.GetPixels();
        Vector4[] result = new Vector4[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            result[i].x = pixels[i].r;
            result[i].y = pixels[i].g;
            result[i].z = pixels[i].b;
            result[i].w = pixels[i].a;
        }

        return result;
    }

    // Funny progress bar
    long timeStart = 0;
    string[] funnyProgressText = new string[]
    {
        "Brushing out tangles...",
        "Applying dry shampoo...",
        "Ruffling plumage...",
        "Shaking vigorously...",
        "Molting old geometry...",
        "Calculating floof density...",
        "Blow drying...",
        "Thinning out the bulk...",
        "Apologizing to displaced vertexes...",
        "This is taking longer than expected (it is not)"
    };

    void SetProgress(float progress)
    {
        long timeNow = System.DateTime.UtcNow.Second;
        long delta = (timeNow - timeStart) / 2;

        if (delta >= funnyProgressText.Length - 1)
            delta = funnyProgressText.Length - 1;
        if (delta < 0)
            delta = 0;

        string funnyText = funnyProgressText[delta];

        EditorUtility.DisplayProgressBar("Baking Cards", funnyText, progress);
    }

    public static Texture2D CopyToReadableTexture(Texture source)
    {
        int width = source.width;
        int height = source.height;

        RenderTexture rt = RenderTexture.GetTemporary(
            width,
            height,
            0,
            RenderTextureFormat.ARGB32,
            RenderTextureReadWrite.Default);

        RenderTexture previous = RenderTexture.active;

        try
        {
            Graphics.Blit(source, rt);
            Texture2D readable = new Texture2D(width, height, TextureFormat.RGBA32, false, false);

            RenderTexture.active = rt;
            readable.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            readable.Apply(false, false);

            return readable;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    public static Color32[] GetPixels32Any(Texture source)
    {
        Texture2D readable = CopyToReadableTexture(source);
        return readable.GetPixels32();
    }

    public void Bake(SkinnedMeshRenderer skinnedMeshRenderer)
    {
        SetProgress(0);
        timeStart = System.DateTime.UtcNow.Second;

        Mesh mesh = skinnedMeshRenderer.sharedMesh;

        Mesh newMesh = Instantiate(mesh);
        newMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        int vertexCount = mesh.vertexCount;

        // original mesh vertexes
        List<Vector3> oldVertexes = new List<Vector3>();
        List<Vector4> oldTangents = new List<Vector4>();
        List<Vector2> oldUv0 = new List<Vector2>();
        List<Vector2> oldUv1 = new List<Vector2>();
        List<Vector2> oldUv2 = new List<Vector2>();
        List<Vector2> oldUv3 = new List<Vector2>();
        List<Vector2> oldUv4 = new List<Vector2>();
        List<Vector2> oldUv5 = new List<Vector2>();
        List<Vector2> oldUv6 = new List<Vector2>();
        List<Vector2> oldUv7 = new List<Vector2>();
        List<Vector3> oldNormal = new List<Vector3>();
        List<Color32> oldColor = new List<Color32>();
        List<BoneWeight> oldWeights = new List<BoneWeight>();
        mesh.GetVertices(oldVertexes);
        mesh.GetTangents(oldTangents);
        mesh.GetUVs(0, oldUv0);
        mesh.GetUVs(1, oldUv1);
        mesh.GetUVs(2, oldUv2);
        mesh.GetUVs(3, oldUv3);
        mesh.GetUVs(4, oldUv4);
        mesh.GetUVs(5, oldUv5);
        mesh.GetUVs(6, oldUv6);
        mesh.GetUVs(7, oldUv7);
        mesh.GetNormals(oldNormal);
        mesh.GetColors(oldColor);
        mesh.GetBoneWeights(oldWeights);
        // force uv0, uv1 and uv2 to be filled out, since that's where we will be putting the feather metadata
        if (oldUv0.Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv0.Add(Vector2.zero);
            }
        }
        if (oldUv1.Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv1.Add(Vector2.zero);
            }
        }
        if (oldUv2.Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv2.Add(Vector2.zero);
            }
        }
        if (oldUv3.Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv3.Add(Vector2.zero);
            }
        }

        // body
        int subMeshCount = mesh.subMeshCount;
        List<int>[] oldTriangles = new List<int>[subMeshCount];// + cardMaterials.Length
        for (int i = 0; i < subMeshCount; i++)
        {
            oldTriangles[i] = new List<int>();
            mesh.GetTriangles(oldTriangles[i], i);
        }

        // Smash UV0 to a single point that's opaque, this is important for the fallback Standard shader since it uses the detail texture as the main texture.
        for (int q = 0; q < foundMaterials.Count; q++)
        {
            // Make sure all the textures are loaded. Otherwise the feathers may show up all broken and strange
            foreach (string propertyName in foundMaterials[q].GetTexturePropertyNames())
            {
                Texture tex = foundMaterials[q].GetTexture(propertyName);
                if (!tex)
                    continue;

                string path = AssetDatabase.GetAssetPath(tex);
                if (path == null)
                    continue;

                AssetDatabase.LoadAssetAtPath<Material>(path);
            }

            float mainUVPosX = 0.125f;
            float mainUVPosY = 0.75f;
            Texture2D cardsTexture = foundMaterials[q].GetTexture("_CardCutoutTexture") as Texture2D;
            if (cardsTexture)
            {
                // Check lots of random places on the texture to find the brightest pixel, for fallback
                Color32[] colors = GetPixels32Any(cardsTexture);
                byte brightest = 0;
                int brightestIdx = 0;
                int testCount = 1024 * 1024;
                for (int i = 0; i < testCount; i++)
                {
                    int idx = Random.Range(0, testCount);
                    if (colors[idx].a > brightest)
                    {
                        brightest = colors[idx].a;
                        brightestIdx = idx;
                    }
                }
                int posX = brightestIdx % cardsTexture.width;
                int posY = brightestIdx / cardsTexture.width;
                mainUVPosX = ((float)posX) / cardsTexture.width;
                mainUVPosY = ((float)posY) / cardsTexture.height;

                // Change this texture from "Single Layer" to "Default", so it works as fallback
                string assetPath = AssetDatabase.GetAssetPath(cardsTexture);
                if (assetPath != null)
                {
                    var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                    if (importer != null)
                    {
                        if (importer.textureType == TextureImporterType.SingleChannel)
                        {
                            Debug.Log("Changing \"" + assetPath + "\" from SingleLayer to Default, this makes it show up correctly in the as fallback material.", cardsTexture);
                            importer.textureType = TextureImporterType.Default;
                            importer.SaveAndReimport();
                        }
                    }
                }
            }
            else
            {
                Debug.LogWarning("Failed to find _CardCutoutTexture, this means fallback material may look broken.", foundMaterials[q]);
            }

            List<int> triangles = oldTriangles[foundMaterialIndxes[q]];
            HashSet<int> nonrepeatedTriangles = new HashSet<int>();
            for (int i = 0; i < triangles.Count; i++)
            {
                nonrepeatedTriangles.Add(triangles[i]);
            }

            foreach (int idx in nonrepeatedTriangles)
            {
                oldUv1[idx] = oldUv0[idx];

                oldUv0[idx] = new Vector2(mainUVPosX, mainUVPosY);
            }
        }

        int blendShapeCount = mesh.blendShapeCount;
        List<Vector3>[] deltaVertices = new List<Vector3>[blendShapeCount];
        List<Vector3>[] deltaNormals = new List<Vector3>[blendShapeCount];
        List<Vector3>[] deltaTangents = new List<Vector3>[blendShapeCount];
        string[] blendShapeNames = new string[blendShapeCount];
        float[] blendShapeWeights = new float[blendShapeCount];
        SetProgress(0.1f);
        for (int i = 0; i < blendShapeCount; i++)
        {
            SetProgress(0.2f);
            Vector3[] newDeltaVertices = new Vector3[vertexCount];
            Vector3[] newDeltaNormals = new Vector3[vertexCount];
            Vector3[] newDeltaTangents = new Vector3[vertexCount];
            mesh.GetBlendShapeFrameVertices(i, 0, newDeltaVertices, newDeltaNormals, newDeltaTangents);
            blendShapeNames[i] = mesh.GetBlendShapeName(i);
            blendShapeWeights[i] = mesh.GetBlendShapeFrameWeight(i, 0);
            deltaVertices[i] = newDeltaVertices.ToList();
            deltaNormals[i] = newDeltaNormals.ToList();
            deltaTangents[i] = newDeltaTangents.ToList();
        }

        for (int q = 0; q < foundMaterials.Count; q++)
        {
            int cardsQuadCount = 0;
            int materialIndex = foundMaterialIndxes[q];

            //Material mat = foundMaterials[q];
            // bool matIsValidNotBaked = foundMaterials[q].shader.name != feathersShaderNameBaked && !mesh.name.EndsWith("_baked");

            string bakedPath = "";
            Material mat = new Material(foundMaterials[q]);
            if (mat.isVariant)
                mat.parent = null;

            mat.shader = Shader.Find(feathersShaderNameBaked); // change the shader to baked

            // trying to get standard shader fallback working
            mat.SetTexture("_MainTex", mat.GetTexture("_CardCutoutTexture"));
            mat.SetTexture("_DetailAlbedoMap", mat.GetTexture("_UndercoatAlbedoTexture"));
            mat.SetColor("_Color", new Color(0.5f, 0.5f, 0.5f, 1.0f));
            mat.SetFloat("_UVSec", 1);
            mat.SetFloat("_Mode", 1);
            mat.SetFloat("_Glossiness", 0.25f);
            mat.SetTextureScale("_MainTex", new Vector2(1, 1));
            mat.SetTextureOffset("_MainTex", new Vector2(0, 0));
            mat.SetTextureScale("_DetailAlbedoMap", new Vector2(1, 1));
            mat.SetTextureOffset("_DetailAlbedoMap", new Vector2(0, 0));
            mat.SetFloat("_Cutoff", 0.8f);
            mat.SetFloat("_GlossMapScale", 1);
            mat.SetFloat("_SmoothnessTextureChannel", 0);
            mat.SetFloat("_Metallic", 0);
            mat.SetFloat("_SpecularHighlights", 1);
            mat.SetFloat("_GlossyReflections", 1);
            mat.SetFloat("_BumpScale", 1);
            mat.SetFloat("_Parallax", 0.02f);
            mat.SetFloat("_OcclusionStrength", 1);
            mat.SetColor("_EmissionColor", new Color(0, 0, 0, 0));
            mat.SetFloat("_DetailNormalMapScale", 1);
            mat.SetFloat("_SrcBlend", 1);
            mat.SetFloat("_DstBlend", 0);
            mat.SetFloat("_ZWrite", 1);

            // VRC toonstandard fallback
            mat.SetInteger("_DetailUV", 1);
            mat.SetInteger("Culling", 0);
            mat.SetFloat("_DetailMultToggle", 0);
            mat.SetFloat("_ShadowAlbedo", 0);
            mat.SetFloat("_LimitBrightness", 0);

            mat.SetFloat("_DetailMultToggle", 1f);
            mat.EnableKeyword("_DETAIL_MULX2");
            mat.EnableKeyword("USE_DETAIL_MAPS");
            mat.DisableKeyword("USE_SPECULAR");
            mat.DisableKeyword("USE_MATCAP");
            mat.DisableKeyword("USE_NORMAL_MAPS");
            mat.DisableKeyword("USE_OCCLUSION_MAP");
            mat.DisableKeyword("USE_RIMLIGHT");
            mat.DisableKeyword("USE_HUE_SHIFT");

            bakedPath = GetAssetBakedPath(foundMaterials[q]);

            AssetDatabase.CreateAsset(mat, bakedPath);

            RenderTexture[] test = DrawMesh(mesh, mat, materialIndex, out cardsQuadCount);
            Vector4[] data0 = ReadTexture(test[0], cardsQuadCount * 4);
            Vector4[] data1 = ReadTexture(test[1], cardsQuadCount * 4);
            Vector4[] data2 = ReadTexture(test[2], cardsQuadCount * 4);
            Vector4[] data3 = ReadTexture(test[3], cardsQuadCount * 4);
            Vector4[] data4 = ReadTexture(test[4], cardsQuadCount * 4);
            Vector4[] data5 = ReadTexture(test[5], cardsQuadCount * 4);

            if (cardsQuadCount == 0)
            {
                Debug.LogWarning(foundMaterials[q].name + " didn't have any cards.");
                continue;
            }
            int cardsVertexCount = cardsQuadCount * 4;
            // export resolution is hardcoded to 1024x1024, so you can't grab any more cards than this.
            if (cardsVertexCount > (1024 * 1024))
            {
                Debug.LogWarning(foundMaterials[q].name + " has over a million vertexes on cards (bruh)");
                continue;
            }

            SetProgress(0.3f);
            for (int i = 0; i < cardsVertexCount; i++)
            {
                if (i % 1000 == 0) SetProgress(0.4f);

                oldVertexes.Add(new Vector3(data0[i].x, data0[i].y, data0[i].z)); // position
                oldTangents.Add(data3[i]); // tangents

                if (oldUv0.Count != 0) oldUv0.Add(new Vector2(data4[i].w, data5[i].w)); // cardAtlasUV
                if (oldUv1.Count != 0) oldUv1.Add(new Vector2(data1[i].z, data1[i].w)); // uv (per card)
                if (oldUv2.Count != 0) oldUv2.Add(new Vector2(data0[i].w, data2[i].w)); // selfShadowDensity, flipbookFrame
                if (oldUv3.Count != 0) oldUv3.Add(new Vector2(data1[i].x, data1[i].y)); // baseUV
                if (oldUv4.Count != 0) oldUv4.Add(Vector2.zero);
                if (oldUv5.Count != 0) oldUv5.Add(Vector2.zero);
                if (oldUv6.Count != 0) oldUv6.Add(Vector2.zero);
                if (oldUv7.Count != 0) oldUv7.Add(Vector2.zero);

                oldNormal.Add(new Vector3(data2[i].x, data2[i].y, data2[i].z)); // relativePositionToOccludingUnitSphere
                oldColor.Add(new Color32(0, 0, 255, 255)); // indicator that it's cards

                // each card is placed on the surface of a triangle, a triangle is made from 3 vertexes.
                // each of thoes vertexes has an index, and a 'weight', that decides where the card is placed on that triangle.
                float bary0 = data4[i].x;
                float bary1 = data4[i].y;
                float bary2 = data4[i].z;
                int index0 = (int)data5[i].x;
                int index1 = (int)data5[i].y;
                int index2 = (int)data5[i].z;

                BoneWeight weight0 = oldWeights[index0];
                BoneWeight weight1 = oldWeights[index1];
                BoneWeight weight2 = oldWeights[index2];

                // all possible weights and indexes that may influence this card
                float[] values =
                {
                    weight0.weight0 * bary0, weight0.weight1 * bary0, weight0.weight2 * bary0, weight0.weight3 * bary0,
                    weight1.weight0 * bary1, weight1.weight1 * bary1, weight1.weight2 * bary1, weight1.weight3 * bary1,
                    weight2.weight0 * bary2, weight2.weight1 * bary2, weight2.weight2 * bary2, weight2.weight3 * bary2,
                };
                int[] indexes =
                {
                    weight0.boneIndex0, weight0.boneIndex1, weight0.boneIndex2, weight0.boneIndex3,
                    weight1.boneIndex0, weight1.boneIndex1, weight1.boneIndex2, weight1.boneIndex3,
                    weight2.boneIndex0, weight2.boneIndex1, weight2.boneIndex2, weight2.boneIndex3,
                };

                // find top 4 highest-weighted bones
                int[] top4 = values
                    .Select((value, index) => new { value, index })
                    .OrderByDescending(x => x.value)
                    .Take(4)
                    .Select(x => x.index)
                    .ToArray();

                BoneWeight weight = new BoneWeight();
                weight.boneIndex0 = indexes[top4[0]];
                weight.boneIndex1 = indexes[top4[1]];
                weight.boneIndex2 = indexes[top4[2]];
                weight.boneIndex3 = indexes[top4[3]];
                float sum = values[top4[0]] + values[top4[1]] + values[top4[2]] + values[top4[3]];
                weight.weight0 = values[top4[0]] / sum;
                weight.weight1 = values[top4[1]] / sum;
                weight.weight2 = values[top4[2]] / sum;
                weight.weight3 = values[top4[3]] / sum;

                oldWeights.Add(weight);
            }

            SetProgress(0.5f);
            // Blend shapes!
            for (int i = 0; i < cardsVertexCount; i++)
            {
                if (i % 1000 == 0) SetProgress(0.6f);
                float bary0 = data4[i].x;
                float bary1 = data4[i].y;
                float bary2 = data4[i].z;
                int index0 = (int)data5[i].x;
                int index1 = (int)data5[i].y;
                int index2 = (int)data5[i].z;

                // Blend shapes are stored in a huge list of vertex offsets, 
                for (int j = 0; j < blendShapeCount; j++)
                {
                    deltaVertices[j].Add(deltaVertices[j][index0] * bary0 + deltaVertices[j][index1] * bary1 + deltaVertices[j][index2] * bary2);
                    deltaNormals[j].Add(deltaNormals[j][index0] * bary0 + deltaNormals[j][index1] * bary1 + deltaNormals[j][index2] * bary2);
                    deltaTangents[j].Add(deltaTangents[j][index0] * bary0 + deltaTangents[j][index1] * bary1 + deltaTangents[j][index2] * bary2);
                }
            }

            List<int> cardTriangles = new List<int>();

            int vertexIndex = vertexCount;
            for (int i = 0; i < cardsQuadCount; i++)
            {
                cardTriangles.Add(vertexIndex + 0);
                cardTriangles.Add(vertexIndex + 1);
                cardTriangles.Add(vertexIndex + 2);

                cardTriangles.Add(vertexIndex + 3);
                cardTriangles.Add(vertexIndex + 2);
                cardTriangles.Add(vertexIndex + 1);

                vertexIndex += 4;
                vertexCount += 4;
            }

            SetProgress(0.7f);

            //oldTriangles[subMeshCount + q] = cardTriangles;
            oldTriangles[materialIndex].AddRange(cardTriangles);
        }

        newMesh.SetVertices(oldVertexes);
        newMesh.SetTangents(oldTangents);
        if (oldUv0.Count != 0) newMesh.SetUVs(0, oldUv0);
        if (oldUv1.Count != 0) newMesh.SetUVs(1, oldUv1);
        if (oldUv2.Count != 0) newMesh.SetUVs(2, oldUv2);
        if (oldUv3.Count != 0) newMesh.SetUVs(3, oldUv3);
        if (oldUv4.Count != 0) newMesh.SetUVs(4, oldUv4);
        if (oldUv5.Count != 0) newMesh.SetUVs(5, oldUv5);
        if (oldUv6.Count != 0) newMesh.SetUVs(6, oldUv6);
        if (oldUv7.Count != 0) newMesh.SetUVs(7, oldUv7);
        newMesh.SetNormals(oldNormal);
        newMesh.SetColors(oldColor);
        newMesh.subMeshCount = subMeshCount; // + cardMaterials.Length

        for (int i = 0; i < oldTriangles.Length; i++)
        {
            newMesh.SetTriangles(oldTriangles[i], i);
        }

        newMesh.boneWeights = oldWeights.ToArray();
        newMesh.bindposes = mesh.bindposes;

        SetProgress(0.8f);
        newMesh.ClearBlendShapes();
        for (int i = 0; i < blendShapeCount; i++)
        {
            newMesh.AddBlendShapeFrame(blendShapeNames[i], blendShapeWeights[i], deltaVertices[i].ToArray(), deltaNormals[i].ToArray(), deltaTangents[i].ToArray());
        }

        newMesh.RecalculateBounds();

        SetProgress(0.9f);

        string baked = GetAssetBakedPath(mesh);
        AssetDatabase.CreateAsset(newMesh, baked);
        AssetDatabase.SaveAssets();
    }
}