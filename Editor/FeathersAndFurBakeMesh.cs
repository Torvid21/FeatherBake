using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using System.Runtime.CompilerServices;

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
    public SkinnedMeshRenderer skinnedMeshRenderer;

    public bool SeparateCardMaterials = false;
    public bool JustCards = false;
    public bool CopyMeshUVsExactly = false;
    public bool PutBaseUVsInUV1 = true;
    public bool VerboseLogging = false;

    string feathersShaderNameBaked = "torvid/Feathers and Fur Baked";
    string feathersShaderName = "normalizedcrow/Feathers and Fur";

    public Mesh mesh;
    public Mesh meshBaked;
    string meshPath;
    string meshPathBaked;
    List<Material> foundMaterials = new List<Material>();
    List<Material> foundMaterialsBaked = new List<Material>();
    List<int> foundMaterialIndxes = new List<int>();
    List<string> foundMaterialPaths = new List<string>();
    List<string> foundMaterialPathsBaked = new List<string>();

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

    void AssignBaked()
    {
        if (!skinnedMeshRenderer)
            return;

        Undo.RecordObject(skinnedMeshRenderer, "Assign Baked");

        skinnedMeshRenderer.sharedMesh = meshBaked;
        Material[] mats = skinnedMeshRenderer.sharedMaterials;
        for (int i = 0; i < foundMaterialIndxes.Count; i++)
        {
            int idx = foundMaterialIndxes[i];
            mats[idx] = foundMaterialsBaked[i];
        }
        skinnedMeshRenderer.sharedMaterials = mats;

        PrefabUtility.RecordPrefabInstancePropertyModifications(skinnedMeshRenderer);
        EditorUtility.SetDirty(skinnedMeshRenderer);
    }


    void AssignNonBaked()
    {
        if (!skinnedMeshRenderer)
            return;

        Undo.RecordObject(skinnedMeshRenderer, "Assign Non Baked");

        skinnedMeshRenderer.sharedMesh = mesh;
        Material[] mats = skinnedMeshRenderer.sharedMaterials;
        for (int i = 0; i < foundMaterialIndxes.Count; i++)
        {
            int idx = foundMaterialIndxes[i];
            mats[idx] = foundMaterials[i];
        }
        skinnedMeshRenderer.sharedMaterials = mats;

        PrefabUtility.RecordPrefabInstancePropertyModifications(skinnedMeshRenderer);
        EditorUtility.SetDirty(skinnedMeshRenderer);
    }

    [HideInCallstack]
    void DebugLog(string message,
    [CallerLineNumber] int lineNumber = 0)
    {
        if (!VerboseLogging)
            return;
    
        Debug.Log(lineNumber + ", " + message);
    }

    // Sorry about the mess here in OnGUI. I am not strong with UI programming >.<
    private void OnGUI()
    {
        EditorGUILayout.LabelField("Bake Cards", EditorStyles.boldLabel);
        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(skinnedMeshRenderer)), new GUIContent("Target", "The new mesh will be placed next to the one you assign here."));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(mesh)));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(meshBaked)));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(cardMaterials)));
        //EditorGUILayout.PropertyField(serializedObject.FindProperty(nameof(cardMaterialsBaked)));
        serializedObject.ApplyModifiedProperties();

        JustCards = EditorGUILayout.Toggle(new GUIContent("Just Feathers", "Generate just the feather geometry, useful for FBX export."), JustCards);
        GUI.enabled = !JustCards;
        SeparateCardMaterials = EditorGUILayout.Toggle(new GUIContent("Separate Materials", "Separates the cards out to a separate material that you need to assign manually."), SeparateCardMaterials);
        GUI.enabled = !CopyMeshUVsExactly;
        PutBaseUVsInUV1 = EditorGUILayout.Toggle(new GUIContent("Put 'Base Coat' in UV1.", "This makes it so the per-feather UVs goe in UV0 and the 'underlying' base coat UVs goes in UV1."), PutBaseUVsInUV1);
        GUI.enabled = true;
        CopyMeshUVsExactly = EditorGUILayout.Toggle(new GUIContent("Copy UVs Directly.", "This option makes the tool copy the mesh UVs 1:1, then add the feather UVs at the end."), CopyMeshUVsExactly);
        VerboseLogging = EditorGUILayout.Toggle(new GUIContent("Verbose Logging.", "This option makes the tool flood the console with debug prints. Useful for finding where/why it broke."), VerboseLogging);

        bool MeshRendererNotAssigned = skinnedMeshRenderer == null;
        bool NoFeatherMaterials = true;
        bool RendererHasNoMesh = true;
        //bool MeshIsInsideFBXError = true;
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
                    EditorGUILayout.HelpBox("Mesh is inside an fbx file. It needs to be duplicated outside for the tool to work reliably.", MessageType.Error);
                    if (GUILayout.Button("Duplicate Mesh and swap mesh"))
                    {
                        Mesh newMesh = Instantiate(mesh);
                        string newPath = filepath + "\\" + mesh.name + ".mesh";
                        if (newPath.StartsWith("Library"))
                            newPath = "Assets" + newPath.Split("Library")[1];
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
            }
        }
        NoFeatherMaterials = foundMaterials.Count == 0;

        bool isSkinned = false;
        if (skinnedMeshRenderer && skinnedMeshRenderer.sharedMesh)
        {
            isSkinned = skinnedMeshRenderer.sharedMesh.bindposeCount != 0;
        }

        bool hasError = !isSkinned || MeshRendererNotAssigned || NoFeatherMaterials || RendererHasNoMesh || meshBaked != null || !foundMaterialsBaked.Contains(null);
        GUI.enabled = !hasError;
        if (GUILayout.Button("Bake Cards"))
        {
            EditorUtility.ClearProgressBar();
            try
            {
                Bake(skinnedMeshRenderer);
            }
            catch
            {
                EditorUtility.DisplayDialog( "Error", "Something went wrong with the feather bake! Check the console for details.", "OK");
                throw;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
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
        else
        {
            if (RendererHasNoMesh)
            {
                EditorGUILayout.HelpBox("Your creature's renderer has no mesh.", MessageType.Error);
            }
            else
            {
                if (NoFeatherMaterials)
                {
                    EditorGUILayout.HelpBox("Your creature doesn't have any feathers or fur. Make sure it uses " + feathersShaderName + ".", MessageType.Error);
                }
                if (!isSkinned)
                {
                    EditorGUILayout.HelpBox("Your creature's mesh is not skinned.", MessageType.Error);
                }
            }
        }

        if (CopyMeshUVsExactly)
        {
            EditorGUILayout.HelpBox("All UVs from the underlying mesh will be copied to the feathers 1:1. If there is room, the father UVs will also be inserted.", MessageType.Warning);
        }
        else
        {
            if (!PutBaseUVsInUV1)
            {
                EditorGUILayout.HelpBox("Not putting Base Coat UVs in UV1 will break fallback shader. You may look broken to players who don't have your custom shader shown.", MessageType.Warning);
            }
        }


        //if (mesh && !meshBaked)
        //{
        //    if (ClickableInfoBox($"Mesh is not baked.", MessageType.Warning))
        //    {
        //        EditorGUIUtility.PingObject(mesh);
        //    }
        //}
        //for (int i = 0; i < foundMaterialIndxes.Count; i++)
        //{
        //    if (foundMaterials[i] && !foundMaterialsBaked[i])
        //    {
        //        if (ClickableInfoBox($"Material {foundMaterials[i]?.name} is not baked.", MessageType.Warning))
        //        {
        //            EditorGUIUtility.PingObject(foundMaterials[i]);
        //        }
        //    }
        //}

        if (!NoFeatherMaterials)
        {
            string combine = foundMaterials.Count == 1 ? "" : "s";
            if (ClickableInfoBox($"Found {foundMaterials.Count} feather/fur material{combine}.", MessageType.Info))
            {
                Selection.objects = foundMaterials.ToArray();
            }
        }
        //EditorGUILayout.HelpBox("If the feathers are the wrong size after baking, re-open the scene and bake again.", MessageType.Info);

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


        EditorGUI.LabelField(new Rect(new Vector2(2, position.height - 60), new Vector2(100, 100)), "Version 6", EditorStyles.boldLabel);
    }

    RenderTexture[] DrawMesh(Mesh mesh, Material mat, int materialIndex, out int quadCount)
    {
        DebugLog("DrawMesh");
        DebugLog("DrawMesh - Creating rendertextures");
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

        DebugLog("DrawMesh - Creating depth texture");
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

        DebugLog("DrawMesh - Set Target");
        Graphics.SetRenderTarget(mrt, depth.depthBuffer);

        GL.Viewport(new Rect(0, 0, sizeX, sizeY));
        GL.Clear(true, true, Color.black);

        Material copy = new Material(mat);

        var counter = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, sizeof(uint));
        counter.SetData(new uint[] { 0 });

        copy.SetBuffer("_GsCounter", counter);
        int pass = copy.FindPass("BakeFeathers");

        // Force it to compile
        ShaderUtil.CompilePass(mat, pass, true);

        copy.SetPass(pass);

        Graphics.SetRandomWriteTarget(7, counter);

        DebugLog("DrawMesh - Draw");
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
        DebugLog("ReadTexture");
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

    Texture2D CopyToReadableTexture(Texture source)
    {
        DebugLog("CopyToReadableTexture");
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

    Color32[] GetPixels32Any(Texture source)
    {
        Texture2D readable = CopyToReadableTexture(source);
        return readable.GetPixels32();
    }

    void Bake(SkinnedMeshRenderer skinnedMeshRenderer)
    {
        DebugLog("Bake");
        SetProgress(0);
        timeStart = System.DateTime.UtcNow.Second;

        Mesh mesh = skinnedMeshRenderer.sharedMesh;

        DebugLog("Create new mesh");
        Mesh newMesh = Instantiate(mesh);
        newMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        int vertexCount = mesh.vertexCount;

        DebugLog("Extract mesh data");
        // original mesh vertexes
        List<Vector3> oldVertexes = new List<Vector3>();
        List<Vector4> oldTangents = new List<Vector4>();
        List<Vector2> oldUvs0 = new List<Vector2>();
        List<Vector2> oldUvs1 = new List<Vector2>();
        List<Vector2> oldUvs2 = new List<Vector2>();
        List<Vector2> oldUvs3 = new List<Vector2>();
        List<Vector2> oldUvs4 = new List<Vector2>();
        List<Vector2> oldUvs5 = new List<Vector2>();
        List<Vector2> oldUvs6 = new List<Vector2>();
        List<Vector2> oldUvs7 = new List<Vector2>();

        List<Vector2>[] oldUv = new List<Vector2>[] {
                        oldUvs0, oldUvs1, oldUvs2, oldUvs3,
                        oldUvs4, oldUvs5, oldUvs6, oldUvs7,
                    };

        List<Vector3> oldNormal = new List<Vector3>();
        List<Color32> oldColor = new List<Color32>();
        List<BoneWeight> oldWeights = new List<BoneWeight>();
        mesh.GetVertices(oldVertexes);
        mesh.GetTangents(oldTangents);
        mesh.GetUVs(0, oldUv[0]);
        mesh.GetUVs(1, oldUv[1]);
        mesh.GetUVs(2, oldUv[2]);
        mesh.GetUVs(3, oldUv[3]);
        mesh.GetUVs(4, oldUv[4]);
        mesh.GetUVs(5, oldUv[5]);
        mesh.GetUVs(6, oldUv[6]);
        mesh.GetUVs(7, oldUv[7]);
        mesh.GetNormals(oldNormal);
        mesh.GetColors(oldColor);
        mesh.GetBoneWeights(oldWeights);
        // force uv0, uv1 and uv2 to be filled out, since that's where we will be putting the feather metadata
        if (oldUv[0].Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv[0].Add(Vector2.zero);
            }
        }
        if (oldUv[1].Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv[1].Add(Vector2.zero);
            }
        }
        if (oldUv[2].Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv[2].Add(Vector2.zero);
            }
        }
        if (oldUv[3].Count == 0)
        {
            for (int i = 0; i < oldVertexes.Count; i++)
            {
                oldUv[3].Add(Vector2.zero);
            }
        }

        DebugLog("Get original triangles");
        // body
        int subMeshCount = mesh.subMeshCount;
        List<int>[] oldTriangles = new List<int>[subMeshCount + (SeparateCardMaterials ? foundMaterials.Count : 0)];
        for (int i = 0; i < subMeshCount; i++)
        {
            oldTriangles[i] = new List<int>();
            mesh.GetTriangles(oldTriangles[i], i);
        }

        // Smash UV0 to a single point that's opaque, this is important for the fallback Standard shader since it uses the detail texture as the main texture.
        for (int q = 0; q < foundMaterials.Count; q++)
        {
            DebugLog(foundMaterials[q] + " Making sure the texture is loaded");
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

            DebugLog(foundMaterials[q] + " Searching for brightest spot in the feather texture to place the UVs at for fallback");
            float mainUVPosX = 0.125f;
            float mainUVPosY = 0.75f;
            Texture2D cardsTexture = foundMaterials[q].GetTexture("_CardCutoutTexture") as Texture2D;
            if (cardsTexture)
            {
                // Check lots of random places on the texture to find the brightest pixel, for fallback
                Color32[] colors = GetPixels32Any(cardsTexture);
                byte brightest = 0;
                int brightestIdx = 0;
                int testCount = 1024*1024;
                for (int i = 0; i < testCount; i++)
                {
                    int idx = Random.Range(0, colors.Length-1);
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
                // Removed this because it would break stuff in poiyomi
                //string assetPath = AssetDatabase.GetAssetPath(cardsTexture);
                //if (assetPath != null)
                //{
                //    var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                //    if (importer != null)
                //    {
                //        if (importer.textureType == TextureImporterType.SingleChannel)
                //        {
                //            Debug.Log("Changing \"" + assetPath + "\" from SingleLayer to Default, this makes it show up correctly in the as fallback material.", cardsTexture);
                //            importer.textureType = TextureImporterType.Default;
                //            importer.SaveAndReimport();
                //        }
                //    }
                //}
            }
            else
            {
                Debug.LogWarning("Failed to find _CardCutoutTexture, this means fallback material may look broken.", foundMaterials[q]);
            }

            DebugLog(foundMaterials[q] + " Swapping UVs");
            List<int> triangles = oldTriangles[foundMaterialIndxes[q]];
            HashSet<int> nonrepeatedTriangles = new HashSet<int>();
            for (int i = 0; i < triangles.Count; i++)
            {
                nonrepeatedTriangles.Add(triangles[i]);
            }

            if (!CopyMeshUVsExactly)
            {
                foreach (int idx in nonrepeatedTriangles)
                {
                    if (PutBaseUVsInUV1)
                    {
                        oldUv[1][idx] = oldUv[0][idx];
                        oldUv[0][idx] = new Vector2(mainUVPosX, mainUVPosY);
                    }
                    else
                    {
                        oldUv[1][idx] = new Vector2(mainUVPosX, mainUVPosY);
                    }
                }
            }
        }

        DebugLog("Extracting blend shape data form orignal mesh");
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

        List<List<int>> cardTrianglesAll = new List<List<int>>();
        for (int q = 0; q < foundMaterials.Count; q++)
        {
            DebugLog(foundMaterials[q] + "copying mesh data like weight painting to feather cards");
            int cardsQuadCount = 0;
            int materialIndex = foundMaterialIndxes[q];

            //Material mat = foundMaterials[q];
            // bool matIsValidNotBaked = foundMaterials[q].shader.name != feathersShaderNameBaked && !mesh.name.EndsWith("_baked");

            DebugLog("un-varianting the material.");
            string bakedPath = "";
            Material mat = new Material(foundMaterials[q]);
            if (mat.isVariant)
                mat.parent = null;

            foundMaterialsBaked[q] = mat;

            mat.shader = Shader.Find(feathersShaderNameBaked); // change the shader to baked

            DebugLog("setting material properties for fallback.");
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
            mat.SetInt("_DetailUV", 1);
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

            DebugLog("create new material in project");
            AssetDatabase.CreateAsset(mat, bakedPath);

            DebugLog("execute geometry shader to extract feather data");
            RenderTexture[] test = DrawMesh(mesh, mat, materialIndex, out cardsQuadCount);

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

            DebugLog("copy data back to CPU");
            Vector4[] data0 = ReadTexture(test[0], cardsVertexCount);
            Vector4[] data1 = ReadTexture(test[1], cardsVertexCount);
            Vector4[] data2 = ReadTexture(test[2], cardsVertexCount);
            Vector4[] data3 = ReadTexture(test[3], cardsVertexCount);
            Vector4[] data4 = ReadTexture(test[4], cardsVertexCount);
            Vector4[] data5 = ReadTexture(test[5], cardsVertexCount);

            DebugLog("Find first free UV slot");
            int FirstFreeUVSlot = -1;
            for (int i = 0; i < 8; i++)
            {
                if (oldUv[i].Count == 0)
                {
                    FirstFreeUVSlot = i;
                    break;
                }
            }

            if (CopyMeshUVsExactly)
            {
                if (FirstFreeUVSlot == -1)
                {
                    Debug.LogWarning("No free UV slots to put the feather UVs in.");
                }
                else
                {
                    Debug.Log("Feathers placed in UV slot: " + FirstFreeUVSlot);
                    // fill it with 0s so it's filled.
                    for (int i = 0; i < vertexCount; i++)
                    {
                        oldUv[FirstFreeUVSlot].Add(Vector2.zero);
                    }
                }
            }

            DebugLog("Extract feather data into arrays");
            SetProgress(0.3f);
            for (int i = 0; i < cardsVertexCount; i++)
            {
                oldVertexes.Add(new Vector3(data0[i].x, data0[i].y, data0[i].z)); // position
                oldTangents.Add(data3[i]); // tangents
                if (!CopyMeshUVsExactly)
                {
                    if (PutBaseUVsInUV1)
                    {
                        if (oldUv[0].Count != 0) oldUv[0].Add(new Vector2(data4[i].w, data5[i].w)); // cardAtlasUV
                        if (oldUv[1].Count != 0) oldUv[1].Add(new Vector2(data1[i].z, data1[i].w)); // uv (per card)
                    }
                    else
                    {
                        if (oldUv[0].Count != 0) oldUv[1].Add(new Vector2(data4[i].w, data5[i].w)); // cardAtlasUV
                        if (oldUv[1].Count != 0) oldUv[0].Add(new Vector2(data1[i].z, data1[i].w)); // uv (per card)
                    }
                    if (oldUv[2].Count != 0) oldUv[2].Add(new Vector2(data0[i].w, data2[i].w)); // selfShadowDensity, flipbookFrame
                    if (oldUv[3].Count != 0) oldUv[3].Add(new Vector2(data1[i].x, data1[i].y)); // baseUV
                    if (oldUv[4].Count != 0) oldUv[4].Add(Vector2.zero);
                    if (oldUv[5].Count != 0) oldUv[5].Add(Vector2.zero);
                    if (oldUv[6].Count != 0) oldUv[6].Add(Vector2.zero);
                    if (oldUv[7].Count != 0) oldUv[7].Add(Vector2.zero);
                }

                oldNormal.Add(new Vector3(data2[i].x, data2[i].y, data2[i].z)); // relativePositionToOccludingUnitSphere
                oldColor.Add(new Color32(0, 0, 255, 255)); // indicator that it's cards
            }

            DebugLog("Copy painted weights to feahers");
            for (int i = 0; i < cardsVertexCount; i++)
            {
                if (i % 1000 == 0) SetProgress(0.4f);

                // each card is placed on the surface of a triangle, a triangle is made from 3 vertexes.
                // each of thoes vertexes has an index, and a 'weight', that decides where the card is placed on that triangle.
                float bary0 = data4[i].x;
                float bary1 = data4[i].y;
                float bary2 = data4[i].z;
                int index0 = (int)data5[i].x;
                int index1 = (int)data5[i].y;
                int index2 = (int)data5[i].z;

                if (CopyMeshUVsExactly)
                {
                    for (int j = 0; j < oldUv.Length; j++)
                    {
                        if (oldUv[j].Count != 0)
                        {
                            if (j == FirstFreeUVSlot)
                            {
                                oldUv[j].Add(new Vector2(data4[i].w, data5[i].w));
                            }
                            else
                            {
                                oldUv[j].Add(oldUv[j][index0] * bary0 + oldUv[j][index1] * bary1 + oldUv[j][index2] * bary2);
                            }
                        }
                    }
                }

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
            DebugLog("Copy blend shapes to feathers");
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

            DebugLog("Fill the triangles array with the new feather triangles");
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
            
            cardTrianglesAll.Add(cardTriangles);
            if(SeparateCardMaterials)
                oldTriangles[subMeshCount + q] = cardTriangles;
            else
                oldTriangles[materialIndex].AddRange(cardTriangles);
        }

        DebugLog("Add all the new feather vertex data to the new mesh");
        newMesh.SetVertices(oldVertexes);
        newMesh.SetTangents(oldTangents);
        if (oldUv[0].Count != 0) newMesh.SetUVs(0, oldUv[0]);
        if (oldUv[1].Count != 0) newMesh.SetUVs(1, oldUv[1]);
        if (oldUv[2].Count != 0) newMesh.SetUVs(2, oldUv[2]);
        if (oldUv[3].Count != 0) newMesh.SetUVs(3, oldUv[3]);
        if (oldUv[4].Count != 0) newMesh.SetUVs(4, oldUv[4]);
        if (oldUv[5].Count != 0) newMesh.SetUVs(5, oldUv[5]);
        if (oldUv[6].Count != 0) newMesh.SetUVs(6, oldUv[6]);
        if (oldUv[7].Count != 0) newMesh.SetUVs(7, oldUv[7]);
        newMesh.SetNormals(oldNormal);
        newMesh.SetColors(oldColor);

        if (SeparateCardMaterials)
            subMeshCount += foundMaterialsBaked.Count;

        newMesh.subMeshCount = subMeshCount;

        DebugLog("Add the feather triangles to the mesh");
        if (JustCards)
        {
            for (int i = 0; i < cardTrianglesAll.Count; i++)
            {
                newMesh.SetTriangles(cardTrianglesAll[i], 0);
            }
        }
        else
        {
            for (int i = 0; i < oldTriangles.Length; i++)
            {
                newMesh.SetTriangles(oldTriangles[i], i);
            }
        }

        DebugLog("Add the bone weights and bind poses");
        newMesh.boneWeights = oldWeights.ToArray();
        newMesh.bindposes = mesh.bindposes;

        DebugLog("Add blend shapes to the new mesh.");
        SetProgress(0.8f);
        newMesh.ClearBlendShapes();
        for (int i = 0; i < blendShapeCount; i++)
        {
            newMesh.AddBlendShapeFrame(blendShapeNames[i], blendShapeWeights[i], deltaVertices[i].ToArray(), deltaNormals[i].ToArray(), deltaTangents[i].ToArray());
        }

        DebugLog("Recalcualte bounds");
        newMesh.RecalculateBounds();

        SetProgress(0.9f);

        DebugLog("Get asset path");
        string baked = GetAssetBakedPath(mesh);
        DebugLog("asset path: " + baked);
        DebugLog("Create Asset");
        AssetDatabase.CreateAsset(newMesh, baked);
        DebugLog("Save Assets");
        AssetDatabase.SaveAssets();

        DebugLog("Done");

    }
}