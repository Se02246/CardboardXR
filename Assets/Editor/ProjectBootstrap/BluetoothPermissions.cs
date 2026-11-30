using System.IO;
using System.Xml;
using UnityEditor.Android;

namespace ProjectBootstrap
{
    // Declares Android Bluetooth runtime permissions required for Nintendo Switch 2 Joy-Con 2
    // direct BLE GATT discovery/connection (plus legacy API <= 30 permissions for older Android devices).
    class BluetoothPermissions : IPostGenerateGradleAndroidProject
    {
        const string k_AndroidNamespace = "http://schemas.android.com/apk/res/android";

        public int callbackOrder => 1;

        public void OnPostGenerateGradleAndroidProject(string path)
        {
            var manifestPath = Path.Combine(path, "src", "main", "AndroidManifest.xml");
            var document = new XmlDocument();
            document.Load(manifestPath);
            var manifest = document.DocumentElement;

            EnsurePermission(document, manifest, "android.permission.BLUETOOTH_SCAN",
                usesPermissionFlags: "neverForLocation", maxSdkVersion: null);
            EnsurePermission(document, manifest, "android.permission.BLUETOOTH_CONNECT",
                usesPermissionFlags: null, maxSdkVersion: null);
            EnsurePermission(document, manifest, "android.permission.BLUETOOTH",
                usesPermissionFlags: null, maxSdkVersion: "30");
            EnsurePermission(document, manifest, "android.permission.BLUETOOTH_ADMIN",
                usesPermissionFlags: null, maxSdkVersion: "30");

            document.Save(manifestPath);
        }

        static void EnsurePermission(XmlDocument document, XmlElement manifest, string permissionName,
            string usesPermissionFlags, string maxSdkVersion)
        {
            foreach (XmlElement existing in manifest.GetElementsByTagName("uses-permission"))
            {
                if (existing.GetAttribute("name", k_AndroidNamespace) == permissionName)
                    return;
            }

            var element = document.CreateElement("uses-permission");
            element.SetAttribute("name", k_AndroidNamespace, permissionName);
            if (!string.IsNullOrEmpty(usesPermissionFlags))
                element.SetAttribute("usesPermissionFlags", k_AndroidNamespace, usesPermissionFlags);
            if (!string.IsNullOrEmpty(maxSdkVersion))
                element.SetAttribute("maxSdkVersion", k_AndroidNamespace, maxSdkVersion);
            manifest.PrependChild(element);
        }
    }
}
