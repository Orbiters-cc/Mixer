using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;

namespace Orbiters.Mixer.Editor.Tests
{
    /// <summary>
    /// An empty scene of a test's own, opened beside the user's scenes from a scene file in a folder of its own (both
    /// removed by <see cref="Close"/>). A file and not <c>NewScene(Additive)</c>: Unity makes no new scene beside an untitled
    /// one with changes, which the Test Runner's own scene can be.
    /// </summary>
    internal sealed class FixtureScene
    {
        public readonly Scene Scene;
        private readonly string folder;

        private FixtureScene(Scene scene, string folder)
        {
            Scene = scene;
            this.folder = folder;
        }

        public static FixtureScene Open(string name)
        {
            string folderName = "__" + name + " " + System.Guid.NewGuid().ToString("N");
            string folder = "Assets/" + folderName;
            AssetDatabase.CreateFolder("Assets", folderName);
            string path = folder + "/" + name + ".unity";
            System.IO.File.WriteAllText(path, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            return new FixtureScene(scene, folder);
        }

        public void Close()
        {
            if (Scene.IsValid() && SceneManager.sceneCount > 1) EditorSceneManager.CloseScene(Scene, true);
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
        }
    }
}
