// Compile-check stand-in for glTFast (the package is not restored locally):
// only the two calls ImportedCar makes. The real assembly comes from
// com.unity.cloud.gltfast in Unity; this file is never in the player.
namespace GLTFast {
    public class GltfImport {
        public System.Threading.Tasks.Task<bool> Load(byte[] data) =>
            System.Threading.Tasks.Task.FromResult(false);
        public System.Threading.Tasks.Task<bool> InstantiateMainSceneAsync(UnityEngine.Transform parent) =>
            System.Threading.Tasks.Task.FromResult(false);
    }
}
