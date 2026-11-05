using UnityEditor;
using UnityEngine;

namespace Astra.Helios.Editor
{
    [UnityEngine.Scripting.APIUpdating.MovedFrom(false, "HeliosDebugger.Editor", "HeliosDebugger.Editor")]
    public sealed class HeliosPinSetupWindow : EditorWindow
    {
        [System.NonSerialized] private string _pin = string.Empty;
        [System.NonSerialized] private string _confirmation = string.Empty;
        [System.NonSerialized] private string _status = string.Empty;

        [MenuItem("Tools/Astra/Helios/Configure Access PIN...", priority = 220)]
        public static void ShowWindow()
        {
            HeliosPinSetupWindow window = GetWindow<HeliosPinSetupWindow>("Astra Helios — PIN");
            window.minSize = new Vector2(360f, 150f);
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Configure Helios access PIN", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "The settings asset stores a salted PBKDF2 hash, never the plaintext PIN.",
                MessageType.Info);

            _pin = EditorGUILayout.PasswordField("PIN", _pin);
            _confirmation = EditorGUILayout.PasswordField("Confirm", _confirmation);

            using (new EditorGUI.DisabledScope(string.IsNullOrEmpty(_pin) || _pin != _confirmation))
            {
                if (GUILayout.Button("Save PIN"))
                    SavePin();
            }

            if (!string.IsNullOrEmpty(_status))
                EditorGUILayout.LabelField(_status);
        }

        private void SavePin()
        {
            HeliosDebuggerSettings settings =
                AssetDatabase.LoadAssetAtPath<HeliosDebuggerSettings>(
                    "Assets/Resources/HeliosDebuggerSettings.asset");
            if (settings == null)
            {
                _status = "Create the HeliosDebugger settings asset first.";
                return;
            }

            HeliosPinAccessPolicy.CreateCredentials(_pin, out string salt, out string hash);
            Undo.RecordObject(settings, "Configure Helios PIN");
            settings.SetPinCredentials(salt, hash);
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            _pin = string.Empty;
            _confirmation = string.Empty;
            _status = "PIN hash saved. Require PIN has been enabled on the settings asset.";
        }

        private void OnDisable()
        {
            _pin = string.Empty;
            _confirmation = string.Empty;
        }
    }
}
