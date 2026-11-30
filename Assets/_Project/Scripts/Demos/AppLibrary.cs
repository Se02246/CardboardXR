using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CardboardXR.Hands;
using CardboardXR.Interaction;
using CardboardXR.Stereo;
using CardboardXR.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace CardboardXR.Demos
{
    public struct StarredPhoneApp : IEquatable<StarredPhoneApp>
    {
        public string PackageName;
        public string ActivityName;
        public string Label;
        public int ColorRgb;
        public string NotificationKey;

        public string ItemId => AppLibrary.PhoneAppPrefix + PackageName;
        public Color Tint => new(((ColorRgb >> 16) & 0xFF) / 255f, ((ColorRgb >> 8) & 0xFF) / 255f, (ColorRgb & 0xFF) / 255f, 1f);

        public bool Equals(StarredPhoneApp other) => PackageName == other.PackageName;
        public override bool Equals(object obj) => obj is StarredPhoneApp other && Equals(other);
        public override int GetHashCode() => PackageName != null ? PackageName.GetHashCode() : 0;
    }

    // Stores real Android phone apps pinned via the star button so they appear in the general AppLibrary
    // and can launch directly in VR without opening the PhoneApps launcher list first.
    public static class PhoneAppShortcutStore
    {
        const string k_PrefsKey = "CardboardXR.StarredPhoneApps";

        static readonly List<StarredPhoneApp> s_Starred = new();
        static readonly Dictionary<string, Texture2D> s_OwnedTextures = new();
        static readonly Dictionary<string, byte[]> s_IconPngs = new();
        static bool s_Loaded;

        public static event Action Changed;
        public static Func<StarredPhoneApp, bool> DirectLaunchHandler { get; set; }
        public static Func<string, bool> IsPackageOpenHandler { get; set; }
        public static StarredPhoneApp? PendingDirectLaunch { get; set; }

        public static bool LaunchNotification(DemoManager demos, string packageName, string label, string notificationKey) =>
            LaunchPackage(demos, packageName, label, notificationKey);

        public static bool LaunchPackage(DemoManager demos, string packageName, string label = null, string notificationKey = null)
        {
            if (string.IsNullOrWhiteSpace(packageName))
                return false;
            var pkg = packageName.Trim();
            EnsureLoaded();
            var app = new StarredPhoneApp
            {
                PackageName = pkg,
                ActivityName = "",
                Label = string.IsNullOrEmpty(label) ? pkg : label,
                ColorRgb = 0x4A6CF7,
                NotificationKey = notificationKey ?? "",
            };
            for (var i = 0; i < s_Starred.Count; i++)
            {
                if (s_Starred[i].PackageName == pkg)
                {
                    app = s_Starred[i];
                    app.NotificationKey = notificationKey ?? "";
                    break;
                }
            }
            return LaunchStarredApp(demos, app);
        }

        public static bool LaunchStarredApp(DemoManager demos, StarredPhoneApp app)
        {
            if (string.IsNullOrWhiteSpace(app.PackageName))
                return false;
            if (DirectLaunchHandler != null && DirectLaunchHandler.Invoke(app))
                return true;
            if (demos == null || demos.Catalog == null)
                return false;
            DemoCatalog.Entry phoneAppsEntry = null;
            var entries = demos.Catalog.Demos;
            for (var i = 0; i < entries.Count; i++)
            {
                if (entries[i] != null && entries[i].Id == "phoneapps")
                {
                    phoneAppsEntry = entries[i];
                    break;
                }
            }
            if (phoneAppsEntry == null)
                return false;
            PendingDirectLaunch = app;
            demos.Enter(phoneAppsEntry);
            return true;
        }

        // Routes URL opens (such as external account/help links in VR apps) inside the in-VR Web Cinema
        // browser rather than calling Application.OpenURL, which would exit CardboardXR.
        public static class VrBrowserRouter
        {
            public static Func<string, bool> DirectOpenUrlHandler { get; set; }
            public static string PendingUrl { get; set; }

            public static bool OpenUrl(DemoManager demos, string url)
            {
                if (string.IsNullOrWhiteSpace(url))
                    return false;
                var trimmed = url.Trim();
                if (!trimmed.Contains("://"))
                    trimmed = "https://" + trimmed;
                if (DirectOpenUrlHandler != null && DirectOpenUrlHandler.Invoke(trimmed))
                    return true;
                if (demos == null || demos.Catalog == null)
                    return false;

                DemoCatalog.Entry browserEntry = null;
                var entries = demos.Catalog.Demos;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (entries[i] != null && entries[i].Id == "browser")
                    {
                        browserEntry = entries[i];
                        break;
                    }
                }
                if (browserEntry == null)
                    return false;
                PendingUrl = trimmed;
                demos.Enter(browserEntry);
                return true;
            }
        }

        public static IReadOnlyList<StarredPhoneApp> Starred
        {
            get
            {
                EnsureLoaded();
                return s_Starred;
            }
        }

        public static bool IsStarred(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
                return false;
            EnsureLoaded();
            for (var i = 0; i < s_Starred.Count; i++)
            {
                if (s_Starred[i].PackageName == packageName)
                    return true;
            }
            return false;
        }

        public static bool ToggleStar(string packageName, string activityName, string label, int colorRgb,
            Texture2D iconTex = null, byte[] iconPng = null)
        {
            if (string.IsNullOrEmpty(packageName))
                return false;
            EnsureLoaded();
            for (var i = 0; i < s_Starred.Count; i++)
            {
                if (s_Starred[i].PackageName != packageName)
                    continue;
                s_Starred.RemoveAt(i);
                RemoveCachedIcon(packageName);
                Save();
                Changed?.Invoke();
                return false;
            }

            s_Starred.Add(new StarredPhoneApp
            {
                PackageName = SanitizeField(packageName),
                ActivityName = SanitizeField(activityName ?? ""),
                Label = SanitizeField(string.IsNullOrWhiteSpace(label) ? packageName : label),
                ColorRgb = colorRgb,
            });
            CacheIcon(packageName, iconPng);
            Save();
            Changed?.Invoke();
            return true;
        }

        public static bool RemoveStar(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
                return false;
            EnsureLoaded();
            for (var i = 0; i < s_Starred.Count; i++)
            {
                if (s_Starred[i].PackageName != packageName)
                    continue;
                s_Starred.RemoveAt(i);
                RemoveCachedIcon(packageName);
                Save();
                Changed?.Invoke();
                return true;
            }
            return false;
        }

        public static Texture2D GetIcon(string packageName)
        {
            if (string.IsNullOrEmpty(packageName))
                return null;
            if (s_OwnedTextures.TryGetValue(packageName, out var existing) && existing != null)
                return existing;

            if (!s_IconPngs.TryGetValue(packageName, out var bytes) || bytes == null || bytes.Length == 0)
            {
                bytes = TryReadIconFromDisk(packageName);
                if (bytes != null && bytes.Length > 0)
                    s_IconPngs[packageName] = bytes;
            }
            if (bytes == null || bytes.Length == 0)
                return null;

            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            if (ImageConversion.LoadImage(tex, bytes, markNonReadable: true))
            {
                s_OwnedTextures[packageName] = tex;
                return tex;
            }
            UnityEngine.Object.Destroy(tex);
            return null;
        }

        public static string Serialize(IReadOnlyList<StarredPhoneApp> items)
        {
            if (items == null || items.Count == 0)
                return "";
            var sb = new StringBuilder();
            for (var i = 0; i < items.Count; i++)
            {
                var item = items[i];
                if (string.IsNullOrEmpty(item.PackageName))
                    continue;
                if (sb.Length > 0)
                    sb.Append('\n');
                sb.Append(SanitizeField(item.PackageName))
                    .Append('\t').Append(SanitizeField(item.ActivityName ?? ""))
                    .Append('\t').Append(SanitizeField(string.IsNullOrWhiteSpace(item.Label) ? item.PackageName : item.Label))
                    .Append('\t').Append(item.ColorRgb.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        public static List<StarredPhoneApp> Deserialize(string raw)
        {
            var result = new List<StarredPhoneApp>();
            if (string.IsNullOrWhiteSpace(raw))
                return result;
            var seen = new HashSet<string>();
            var lines = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                var parts = lines[i].Split('\t');
                if (parts.Length < 4 || string.IsNullOrWhiteSpace(parts[0]))
                    continue;
                var pkg = parts[0].Trim();
                if (!seen.Add(pkg))
                    continue;
                int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var rgb);
                result.Add(new StarredPhoneApp
                {
                    PackageName = pkg,
                    ActivityName = parts[1].Trim(),
                    Label = string.IsNullOrWhiteSpace(parts[2]) ? pkg : parts[2].Trim(),
                    ColorRgb = rgb,
                });
            }
            return result;
        }

        static string SanitizeField(string value) =>
            (value ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        static void EnsureLoaded()
        {
            if (s_Loaded)
                return;
            s_Loaded = true;
            s_Starred.Clear();
            s_Starred.AddRange(Deserialize(PlayerPrefs.GetString(k_PrefsKey, "")));
        }

        static void Save()
        {
            PlayerPrefs.SetString(k_PrefsKey, Serialize(s_Starred));
            PlayerPrefs.Save();
        }

        static string IconPath(string packageName)
        {
            var safe = new StringBuilder(packageName.Length);
            foreach (var c in packageName)
                safe.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-' ? c : '_');
            return Path.Combine(Application.persistentDataPath, "phone_icons", safe + ".png");
        }

        static void CacheIcon(string packageName, byte[] iconPng)
        {
            if (iconPng == null || iconPng.Length == 0)
                return;
            s_IconPngs[packageName] = iconPng;
            if (s_OwnedTextures.TryGetValue(packageName, out var oldTex) && oldTex != null)
                UnityEngine.Object.Destroy(oldTex);
            s_OwnedTextures.Remove(packageName);
            try
            {
                var path = IconPath(packageName);
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, iconPng);
            }
            catch (Exception) { }
        }

        static byte[] TryReadIconFromDisk(string packageName)
        {
            try
            {
                var path = IconPath(packageName);
                if (File.Exists(path))
                    return File.ReadAllBytes(path);
            }
            catch (Exception) { }
            return null;
        }

        static void RemoveCachedIcon(string packageName)
        {
            s_IconPngs.Remove(packageName);
            if (s_OwnedTextures.TryGetValue(packageName, out var tex) && tex != null)
                UnityEngine.Object.Destroy(tex);
            s_OwnedTextures.Remove(packageName);
            try
            {
                var path = IconPath(packageName);
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception) { }
        }
    }

    public enum SpatialFolderScope
    {
        Apps,
        Environments,
    }

    public sealed class SpatialFolder
    {
        public string Id;
        public string Name;
        public readonly List<string> ItemIds = new();
    }

    // Persists user-created App and Environment folders in PlayerPrefs with unique item ownership
    // per scope so items grouped into a folder disappear from the root grid cleanly.
    public static class SpatialFolderStore
    {
        public const string AppFoldersPrefsKey = "CardboardXR.AppFolders";
        public const string EnvFoldersPrefsKey = "CardboardXR.EnvFolders";
        public const string AppFolderPrefix = "folder:apps:";
        public const string EnvFolderPrefix = "folder:env:";

        static readonly List<SpatialFolder> s_AppFolders = new();
        static readonly List<SpatialFolder> s_EnvFolders = new();
        static bool s_AppsLoaded;
        static bool s_EnvsLoaded;

        public static event Action<SpatialFolderScope> Changed;

        public static bool IsFolderId(string id) =>
            !string.IsNullOrEmpty(id) &&
            (id.StartsWith(AppFolderPrefix, StringComparison.Ordinal) ||
             id.StartsWith(EnvFolderPrefix, StringComparison.Ordinal));

        public static void ReloadForTests()
        {
            s_AppsLoaded = false;
            s_EnvsLoaded = false;
            s_AppFolders.Clear();
            s_EnvFolders.Clear();
        }

        public static void Clear(SpatialFolderScope scope)
        {
            EnsureLoaded(scope);
            var list = ListFor(scope);
            if (list.Count == 0)
                return;
            list.Clear();
            Save(scope);
            Changed?.Invoke(scope);
        }

        public static IReadOnlyList<SpatialFolder> GetFolders(SpatialFolderScope scope)
        {
            EnsureLoaded(scope);
            return ListFor(scope);
        }

        public static SpatialFolder GetFolder(SpatialFolderScope scope, string folderId)
        {
            if (string.IsNullOrEmpty(folderId))
                return null;
            EnsureLoaded(scope);
            var list = ListFor(scope);
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Id, folderId, StringComparison.Ordinal))
                    return list[i];
            }
            return null;
        }

        public static SpatialFolder FindFolderContaining(SpatialFolderScope scope, string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
                return null;
            EnsureLoaded(scope);
            var list = ListFor(scope);
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].ItemIds.Contains(itemId))
                    return list[i];
            }
            return null;
        }

        public static bool IsItemInAnyFolder(SpatialFolderScope scope, string itemId) =>
            FindFolderContaining(scope, itemId) != null;

        public static SpatialFolder CreateFolder(SpatialFolderScope scope, string name = null,
            IEnumerable<string> initialItems = null)
        {
            EnsureLoaded(scope);
            var list = ListFor(scope);
            var prefix = PrefixFor(scope);

            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < list.Count; i++)
            {
                usedIds.Add(list[i].Id);
                usedNames.Add(list[i].Name);
            }

            var idNum = 1;
            while (usedIds.Contains(prefix + idNum))
                idNum++;

            string resolvedName;
            var cleaned = SanitizeField(name);
            if (!string.IsNullOrEmpty(cleaned))
            {
                resolvedName = cleaned;
            }
            else
            {
                var nameNum = 1;
                while (usedNames.Contains($"Cartella {nameNum}") || usedNames.Contains($"Folder {nameNum}"))
                    nameNum++;
                resolvedName = AppLocalization.T($"Folder {nameNum}", $"Cartella {nameNum}");
            }

            var folder = new SpatialFolder
            {
                Id = prefix + idNum,
                Name = resolvedName,
            };

            if (initialItems != null)
            {
                foreach (var rawItem in initialItems)
                {
                    var itemId = SanitizeItemId(rawItem);
                    if (!IsValidMemberId(itemId))
                        continue;
                    RemoveItemFromListInternal(list, itemId);
                    if (!folder.ItemIds.Contains(itemId))
                        folder.ItemIds.Add(itemId);
                }
            }

            list.Add(folder);
            Save(scope);
            Changed?.Invoke(scope);
            return folder;
        }

        public static bool RenameFolder(SpatialFolderScope scope, string folderId, string newName)
        {
            var cleaned = SanitizeField(newName);
            if (string.IsNullOrEmpty(cleaned))
                return false;
            var folder = GetFolder(scope, folderId);
            if (folder == null || string.Equals(folder.Name, cleaned, StringComparison.Ordinal))
                return false;
            folder.Name = cleaned;
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static bool DeleteFolder(SpatialFolderScope scope, string folderId)
        {
            if (string.IsNullOrEmpty(folderId))
                return false;
            EnsureLoaded(scope);
            var list = ListFor(scope);
            for (var i = 0; i < list.Count; i++)
            {
                if (!string.Equals(list[i].Id, folderId, StringComparison.Ordinal))
                    continue;
                list.RemoveAt(i);
                Save(scope);
                Changed?.Invoke(scope);
                return true;
            }
            return false;
        }

        public static bool AddItemToFolder(SpatialFolderScope scope, string folderId, string itemId)
        {
            var clean = SanitizeItemId(itemId);
            if (!IsValidMemberId(clean))
                return false;
            var folder = GetFolder(scope, folderId);
            if (folder == null)
                return false;
            if (folder.ItemIds.Contains(clean))
                return false;
            RemoveItemFromListInternal(ListFor(scope), clean);
            folder.ItemIds.Add(clean);
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static bool RemoveItemFromFolder(SpatialFolderScope scope, string folderId, string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
                return false;
            var folder = GetFolder(scope, folderId);
            if (folder == null || !folder.ItemIds.Remove(itemId))
                return false;
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static bool ToggleItemInFolder(SpatialFolderScope scope, string folderId, string itemId)
        {
            var clean = SanitizeItemId(itemId);
            if (!IsValidMemberId(clean))
                return false;
            var folder = GetFolder(scope, folderId);
            if (folder == null)
                return false;
            if (folder.ItemIds.Remove(clean))
            {
                Save(scope);
                Changed?.Invoke(scope);
                return false;
            }
            RemoveItemFromListInternal(ListFor(scope), clean);
            folder.ItemIds.Add(clean);
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static bool MoveItemInFolder(SpatialFolderScope scope, string folderId, int fromIndex, int delta)
        {
            var folder = GetFolder(scope, folderId);
            if (folder == null || !AppLibrary.MoveItem(folder.ItemIds, fromIndex, delta))
                return false;
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static bool MoveItemToIndex(SpatialFolderScope scope, string folderId, int fromIndex, int toIndex)
        {
            var folder = GetFolder(scope, folderId);
            if (folder == null || !AppLibrary.MoveItemToIndex(folder.ItemIds, fromIndex, toIndex))
                return false;
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static bool RemoveItemFromAllFolders(SpatialFolderScope scope, string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
                return false;
            EnsureLoaded(scope);
            if (!RemoveItemFromListInternal(ListFor(scope), itemId))
                return false;
            Save(scope);
            Changed?.Invoke(scope);
            return true;
        }

        public static string Serialize(IReadOnlyList<SpatialFolder> folders)
        {
            if (folders == null || folders.Count == 0)
                return "";
            var sb = new StringBuilder();
            for (var i = 0; i < folders.Count; i++)
            {
                var f = folders[i];
                if (f == null || string.IsNullOrWhiteSpace(f.Id))
                    continue;
                if (sb.Length > 0)
                    sb.Append('\n');
                sb.Append(SanitizeField(f.Id)).Append('\t').Append(SanitizeField(string.IsNullOrWhiteSpace(f.Name) ? f.Id : f.Name)).Append('\t');
                var firstItem = true;
                for (var j = 0; j < f.ItemIds.Count; j++)
                {
                    var item = SanitizeItemId(f.ItemIds[j]);
                    if (!IsValidMemberId(item))
                        continue;
                    if (!firstItem)
                        sb.Append('|');
                    sb.Append(item);
                    firstItem = false;
                }
            }
            return sb.ToString();
        }

        public static List<SpatialFolder> Deserialize(string raw, SpatialFolderScope scope)
        {
            var result = new List<SpatialFolder>();
            if (string.IsNullOrWhiteSpace(raw))
                return result;

            var prefix = PrefixFor(scope);
            var seenFolderIds = new HashSet<string>(StringComparer.Ordinal);
            var claimedItems = new HashSet<string>(StringComparer.Ordinal);
            var lines = raw.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                var parts = lines[i].Split('\t');
                if (parts.Length < 2)
                    continue;
                var id = SanitizeField(parts[0]);
                if (string.IsNullOrEmpty(id) || !id.StartsWith(prefix, StringComparison.Ordinal) || !seenFolderIds.Add(id))
                    continue;
                var name = SanitizeField(parts[1]);
                if (string.IsNullOrEmpty(name))
                    name = $"Cartella {result.Count + 1}";

                var folder = new SpatialFolder { Id = id, Name = name };
                if (parts.Length >= 3 && !string.IsNullOrEmpty(parts[2]))
                {
                    var items = parts[2].Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
                    for (var j = 0; j < items.Length; j++)
                    {
                        var itemId = SanitizeItemId(items[j]);
                        if (IsValidMemberId(itemId) && claimedItems.Add(itemId))
                            folder.ItemIds.Add(itemId);
                    }
                }
                result.Add(folder);
            }
            return result;
        }

        static string PrefsKey(SpatialFolderScope scope) =>
            scope == SpatialFolderScope.Apps ? AppFoldersPrefsKey : EnvFoldersPrefsKey;

        static string PrefixFor(SpatialFolderScope scope) =>
            scope == SpatialFolderScope.Apps ? AppFolderPrefix : EnvFolderPrefix;

        static List<SpatialFolder> ListFor(SpatialFolderScope scope) =>
            scope == SpatialFolderScope.Apps ? s_AppFolders : s_EnvFolders;

        static void EnsureLoaded(SpatialFolderScope scope)
        {
            if (scope == SpatialFolderScope.Apps)
            {
                if (s_AppsLoaded)
                    return;
                s_AppsLoaded = true;
                s_AppFolders.Clear();
                s_AppFolders.AddRange(Deserialize(PlayerPrefs.GetString(AppFoldersPrefsKey, ""), SpatialFolderScope.Apps));
            }
            else
            {
                if (s_EnvsLoaded)
                    return;
                s_EnvsLoaded = true;
                s_EnvFolders.Clear();
                s_EnvFolders.AddRange(Deserialize(PlayerPrefs.GetString(EnvFoldersPrefsKey, ""), SpatialFolderScope.Environments));
            }
        }

        static void Save(SpatialFolderScope scope)
        {
            PlayerPrefs.SetString(PrefsKey(scope), Serialize(ListFor(scope)));
            PlayerPrefs.Save();
        }

        static bool RemoveItemFromListInternal(List<SpatialFolder> list, string itemId)
        {
            var removed = false;
            for (var i = 0; i < list.Count; i++)
            {
                if (list[i].ItemIds.Remove(itemId))
                    removed = true;
            }
            return removed;
        }

        static bool IsValidMemberId(string itemId) =>
            !string.IsNullOrEmpty(itemId) &&
            !IsFolderId(itemId) &&
            !string.Equals(itemId, AppLibrary.AddPhoneAppId, StringComparison.Ordinal) &&
            !string.Equals(itemId, AppLibrary.FolderAddItemId, StringComparison.Ordinal);

        static string SanitizeField(string value) =>
            (value ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();

        static string SanitizeItemId(string value) =>
            SanitizeField(value).Replace("|", "").Replace(",", "");
    }

    // Apple Vision Pro-style motion curves and radial honeycomb stagger timings used across
    // AppLibrary open/close, view switching, and folder bloom transitions.
    public static class VisionMotion
    {
        public const float k_OpenDuration = 0.34f;
        public const float k_CloseDuration = 0.22f;
        public const float k_SwitchInDuration = 0.32f;
        public const float k_SwitchOutDuration = 0.18f;
        public const float k_FolderInDuration = 0.34f;
        public const float k_FolderOutDuration = 0.20f;
        public const float k_MaxStaggerSeconds = 0.085f;

        static readonly float s_SpringNorm = RawSpring(1f);

        static float RawSpring(float t) =>
            1f - Mathf.Exp(-6.8f * t) * (Mathf.Cos(6.6f * t) + 0.5f * Mathf.Sin(6.6f * t));

        public static float EvaluateSpringOut(float t01)
        {
            var t = Mathf.Clamp01(t01);
            if (t <= 0f)
                return 0f;
            if (t >= 1f)
                return 1f;
            return RawSpring(t) / s_SpringNorm;
        }

        public static float EvaluateSmoothOut(float t01)
        {
            var t = Mathf.Clamp01(t01);
            var inv = 1f - t;
            return 1f - inv * inv * inv * inv;
        }

        public static float EvaluateExit(float t01)
        {
            var t = Mathf.Clamp01(t01);
            return t * t * (3f - 2f * t);
        }

        public static float ComputeRadialStagger(Vector2 pos, float maxRadius, float maxDelay = k_MaxStaggerSeconds)
        {
            if (maxDelay <= 0f || maxRadius <= 1e-3f)
                return 0f;
            return Mathf.Clamp01(pos.magnitude / maxRadius) * maxDelay;
        }
    }

    // The app library, like visionOS's or Quest's: a grid of app icons and names above the settings
    // panel, which its Apps button shows and hides. The lobby comes first, then each demo in the
    // catalog; pick one and the panel closes and that app opens, from wherever you are, so there's no
    // need to go back to the lobby between demos (DemoManager restores what one demo switched on
    // before applying the next's needs). The app running now is marked with a dot under its name.
    // Looking at an app shows its one-line tagline under the grid. Entering the lobby opens the
    // settings panel with the library showing (Open, from LobbyFlow), since the lobby is only a room
    // to start from. Part of the settings panel, so it follows the panel and
    // closes with it. Tiles are built at runtime from the catalog, so a new demo needs only a catalog
    // entry. A page holds k_Rows rows, so the library stays as short however many demos there are; with
    // more apps than that, arrows either side of the grid turn the page, dots under it say which page
    // it is, and it opens on the page with the app that's running. The "libraryRows" launch option
    // makes pages shorter, to try paging with few demos. Lives on an object that's always active (the
    // Demos object), and shows and hides m_Root. Logs [Demos].
    public class AppLibrary : MonoBehaviour
    {
        // In dp: each app's cell, its icon tile, and the gaps between cells and around the grid.
        public const float k_CellWidth = 128f;
        // Kept short, so it sits at eye level with the settings panel close below it.
        public const float k_CellHeight = 124f;
        const float k_IconSize = 76f;
        const float k_Gap = 8f;
        const float k_Padding = 16f;
        const float k_TaglineHeight = 28f;
        public const int k_Columns = 3;
        // Rows a page: two keep the library short enough to sit at eye level with the settings panel
        // close below it. A third row would push the panel 5 degrees further down, and each row after
        // that 5 more.
        public const int k_Rows = 2;
        // When there's more than a page: an arrow either side of the grid, and a row of page dots
        // between the grid and the tagline.
        const float k_ArrowSize = M3Theme.k_Target;
        const float k_DotsHeight = 14f;
        const float k_DotSize = 6f;
        const float k_ActiveDotWidth = 16f;
        const float k_DotSpacing = 12f;
        // Compact vertical smartphone form factor when docked on the user's open palm (2 cols x 3 rows).
        const int k_PalmColumns = 2;
        const int k_PalmRows = 3;
        const float k_PalmPagerRowHeight = 52f;
        internal const string ReorderPrompt = k_ReorderPrompt;
        const string k_ReorderPrompt = "Trascina un'icona per spostarla o eliminala nel cestino";
        const string k_GrabPrompt = "Rilascia per spostare o trascina nel cestino";
        const string k_OrderPrefsKey = "CardboardXR.AppLibraryOrder";
        const string k_EnvOrderPrefsKey = "CardboardXR.EnvLibraryOrder";
        const string k_HiddenSystemAppsPrefsKey = "CardboardXR.HiddenSystemApps";
        const float k_GrabEdgeMarginDp = 64f;
        const float k_GrabEdgeDwellSeconds = 0.52f;
        public const string LobbyId = "lobby";
        public const string HiddenPhoneAppsId = "phoneapps";
        public const string HiddenBrowserId = "browser";
        public const string MediaAppId = "media";
        public const string AddPhoneAppId = "__add_phone_app__";
        public const string FolderAddItemId = "__folder_add_item__";
        public const string PhoneAppPrefix = "phoneapp:";
        const float k_PhonePickerHeaderHeight = 52f;
        const float k_PhonePickerPollInterval = 0.30f;
        const float k_AppHeaderHeight = 46f;
        const float k_FolderPickGuardSeconds = 0.22f;

        public struct PhoneAppPickerEntry
        {
            public string PackageName;
            public string ActivityName;
            public string Label;
            public Color Tint;
            public int ColorRgb;
            public int AndroidIndex;
            public string SystemItemId;
            public string SystemIcon;
            public bool IsSystemApp => !string.IsNullOrEmpty(SystemItemId);
        }
        // Picks this soon after the library appears are ignored: it opens where the user is looking,
        // and the pinch that opened it (or a flicker of it) landed on a tile 0.6 s later, reopening the
        // demo just left.
        const float k_PickGuardSeconds = 0.8f;

        struct LibraryItem
        {
            public string ItemId;
            public DemoCatalog.Entry Entry;
            public StarredPhoneApp? PhoneApp;
            public SpatialFolder Folder;
            public string Title;
            public string Tagline;
            public string Icon;
            public Color Tint;
            public Texture2D CustomIcon;
            public bool IsFolderAddButton;
            public bool IsFolderPickerItem;
            public bool IsInCurrentFolder;
            public bool IsFolder => Folder != null;
        }

        sealed class TileRecord
        {
            public LibraryItem Item;
            public RectTransform Cell;
            public Vector2 SlotPos;
            public GameObject Running;
            public Image SelectionRing;
            public GameObject FolderAddedBadge;
            public int Index;
        }

        sealed class PhonePickerTileRecord
        {
            public PhoneAppPickerEntry Entry;
            public Image BadgeBg;
            public TMP_Text BadgeInitials;
            public Image IconBacking;
            public RawImage IconImage;
            public GameObject StarredBadge;
        }

        sealed class EnvironmentBubbleRecord
        {
            public string AssetId;
            public int EnvIndex;
            public int EditableIndex;
            public bool InFolderView;
            public RectTransform Cell;
            public Vector2 SlotPos;
            public Image ActiveRing;
            public GameObject ActiveDot;
        }

        enum EnvPickerMode
        {
            MyEnvironments,
            PolyHavenCategories,
            PolyHavenBrowse,
            CinemaColors,
            FolderView,
            FolderPicker,
            BuiltInRestore,
        }

        enum GridTransitionKind
        {
            None,
            Open,
            Close,
            SwitchView,
            FolderOpen,
            FolderClose,
            PageTurn,
        }

        struct AnimatedBubble
        {
            public RectTransform Rect;
            public CanvasGroup Group;
            public Vector2 FromPos;
            public Vector2 ToPos;
            public float Delay;
            public float StartScale;
        }

        public const float k_EnvBubbleSize = 82f;
        public const float k_EnvCellWidth = 120f;
        public const float k_EnvCellHeight = 114f;
        const float k_EnvColStep = 126f;
        const float k_EnvRowStep = 118f;
        const float k_EnvPickGuardSeconds = 0.35f;
        const int k_EnvBrowsePerPage = 12;
        const float k_EnvHeaderHeight = 56f;
        const float k_EnvFooterHeight = 38f;
        const float k_EnvMinPanelWidth = 560f;

        [SerializeField] DemoManager m_Demos;
        [SerializeField] SettingsSummoner m_Settings;
        [Tooltip("The settings panel's Apps button, shown selected while the library shows.")]
        [SerializeField] M3Button m_AppsButton;
        [Tooltip("The settings panel's Reorder toggle button.")]
        [SerializeField] M3Button m_ReorderButton;
        [Tooltip("The library's surface, under the settings panel, shown and hidden.")]
        [SerializeField] RectTransform m_Root;
        [Tooltip("Where the tiles go.")]
        [SerializeField] RectTransform m_Grid;
        [SerializeField] TMP_Text m_Tagline;
        [Header("The lobby, which isn't in the catalog")]
        [SerializeField] string m_LobbyTitle = "Lobby";
        [SerializeField] string m_LobbyTagline = "A quiet room to start from";
        [SerializeField] string m_LobbyIcon = "home";
        [SerializeField] Color m_LobbyTint = new(0.29f, 0.36f, 0.54f);

        static AppLibrary s_Instance;

        readonly List<TileRecord> m_Tiles = new();
        readonly List<GameObject> m_Cells = new();
        readonly List<Image> m_Dots = new();
        readonly List<string> m_OrderedIds = new();
        readonly List<string> m_EnvRootOrderedIds = new();
        readonly List<EnvironmentBubbleRecord> m_EnvBubbles = new();
        readonly Dictionary<string, List<RawImage>> m_EnvThumbImages = new(StringComparer.Ordinal);
        readonly Dictionary<string, TMP_Text> m_EnvProgressLabels = new(StringComparer.Ordinal);
        readonly Dictionary<string, GameObject> m_EnvProgressBadges = new(StringComparer.Ordinal);
        readonly Dictionary<string, GameObject> m_EnvDownloadedBadges = new(StringComparer.Ordinal);
        readonly List<PhoneAppPickerEntry> m_PhoneCatalog = new();
        readonly List<PhonePickerTileRecord> m_PhonePickerTiles = new();
        readonly Dictionary<string, Texture2D> m_PhonePickerIcons = new(StringComparer.Ordinal);
        readonly Dictionary<string, byte[]> m_PhonePickerIconPngs = new(StringComparer.Ordinal);
        readonly List<RectTransform> m_IncomingBubbleScratch = new();
        readonly List<AnimatedBubble> m_AnimBubbles = new();
        RectTransform m_EnvironmentsGrid;
        RectTransform m_PhonePickerGrid;
        RectTransform m_AppHeader;
        M3Button m_Previous;
        M3Button m_Next;
        M3Button m_EnvPrevious;
        M3Button m_EnvNext;
        M3Button m_PhonePickerPrev;
        M3Button m_PhonePickerNext;
        TMP_Text m_PhonePickerPageLabel;
        TMP_Text m_PhonePickerStatusLabel;
        Image m_TaglinePill;
        public const int k_HoneycombPerPage = 13;

        int m_Rows = k_Rows;
        int m_Columns = k_Columns;
        bool m_HasLibraryRowsOverride;
        bool m_PortraitMode;
        bool m_ReorderMode;
        string m_ReorderSelectedId;
        string m_OpenAppFolderId;
        bool m_AppFolderManageMode;
        bool m_AppFolderPickerMode;
        string m_OpenEnvFolderId;
        bool m_EnvFolderManageMode;
        float m_FolderOpenedAt = float.NegativeInfinity;
        bool m_SuppressFolderChangeRebuild;
        int m_Page;
        int m_Pages = 1;
        float m_ShownAt = float.NegativeInfinity;
        float m_EnvShownAt = float.NegativeInfinity;
        float m_LastRotaryTurn = float.NegativeInfinity;
        bool m_Built;
        bool m_HomeLibraryDirty;
        bool m_EnvironmentsBuilt;
        bool m_EnvironmentsShown;
        bool m_PhonePickerShown;
        bool m_HasTestPhoneCatalog;
        int m_PhonePickerPage;
        int m_PhonePickerTotalPages = 1;
        float m_PhonePickerShownAt = float.NegativeInfinity;
        float m_NextPhonePollAt;
        int m_KnownPhoneListVersion = -1;
        int m_KnownPhoneIconsVersion = -1;
        string m_PhonePickerStatus = "";

        RectTransform m_AnimIncomingView;
        CanvasGroup m_AnimIncomingGroup;
        GameObject m_OutgoingGhost;
        RectTransform m_OutgoingPersistent;
        CanvasGroup m_OutgoingGroup;
        GridTransitionKind m_AnimKind;
        float m_AnimElapsed;
        float m_AnimDuration;
        float m_OutgoingElapsed;
        float m_OutgoingDuration;
        float m_OutgoingTargetScale = 0.88f;
        Vector2 m_AnimStartSize;
        Vector2 m_AnimTargetSize;
        bool m_AnimateSize;
        bool m_AnimActive;
        bool m_OutgoingActive;
        bool m_ClosingAnimActive;
        float m_CloseAnimElapsed;
        RectTransform m_ClosingView;
        GridTransitionKind m_NextAppsTransition;
        Vector2? m_PendingAppFolderOrigin;
        GridTransitionKind m_NextEnvTransition;
        Vector2? m_PendingEnvOrigin;
        GridTransitionKind m_NextPickerTransition;

#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject m_PhoneAppHost;
#endif

        EnvPickerMode m_EnvMode = EnvPickerMode.MyEnvironments;
        int m_PendingCinemaEnvIndex = -1;
        int m_EnvMyPage;
        int m_EnvBrowsePage;
        int m_EnvFolderPage;
        int m_EnvTotalPages = 1;
        string m_SelectedCategoryApiName;
        string m_SelectedCategoryTitleIt;
        string m_EnvSearchQuery = "";
        bool m_EnvManageMode;
        bool m_CatalogFetching;
        string m_EnvStatusMessage = "";
        IReadOnlyList<PolyHavenAssetEntry> m_PolyHavenCatalog;
        EnvironmentSearchKeyboard m_SearchKeyboard;
        EnvironmentSearchKeyboard m_FolderRenameKeyboard;
        SpatialFolderScope m_RenamingScope;
        string m_RenamingFolderId;

        bool m_IsGrabbing;
        bool m_GrabIsEnvironment;
        string m_GrabbedItemId;
        int m_GrabbedSourceIndex = -1;
        int m_GrabbedTargetIndex = -1;
        RectTransform m_GrabbedRect;
        float m_EdgeDwellTime;
        int m_EdgeDwellDir;
        bool m_GrabHoveredTrash;
        Vector2? m_SimulatedGrabLocalPos;
        bool m_SimulatedGrabHoverTrash;
        GazePointer m_GazePointer;
        float m_JigglePhaseTime;

        static readonly HashSet<string> s_HiddenSystemApps = new(StringComparer.Ordinal);
        static bool s_HiddenSystemAppsLoaded;

        public bool IsGrabbing => m_IsGrabbing;
        public string GrabbedItemId => m_GrabbedItemId;
        public int GrabbedTargetIndex => m_GrabbedTargetIndex;
        public bool IsGrabHoveredTrash => m_GrabHoveredTrash;
        public bool IsEnvManageMode => m_EnvManageMode;
        public IReadOnlyList<string> EnvRootOrderedIds => m_EnvRootOrderedIds;

        public static bool IsReorderModeGlobal => s_Instance != null && s_Instance.m_ReorderMode;
        public bool IsReorderMode => m_ReorderMode;
        public static event Action<bool> ReorderModeChanged;
        public bool IsShown => !m_EnvironmentsShown && !m_PhonePickerShown && m_Root != null && M3Fade.IsShown(m_Root.gameObject);
        public bool IsEnvironmentsShown => m_EnvironmentsShown && m_Root != null && M3Fade.IsShown(m_Root.gameObject);
        public bool IsCinemaColorPickerShown => m_EnvironmentsShown && m_EnvMode == EnvPickerMode.CinemaColors;
        public bool IsPhonePickerShown => m_PhonePickerShown && m_Root != null && M3Fade.IsShown(m_Root.gameObject);
        public string OpenAppFolderId => m_OpenAppFolderId;
        public bool IsAppFolderOpen => !string.IsNullOrEmpty(m_OpenAppFolderId);
        public bool IsAppFolderPickerOpen => IsAppFolderOpen && m_AppFolderPickerMode;
        public string OpenEnvFolderId => m_OpenEnvFolderId;
        public bool IsEnvFolderOpen => !string.IsNullOrEmpty(m_OpenEnvFolderId) && (m_EnvMode == EnvPickerMode.FolderView || m_EnvMode == EnvPickerMode.FolderPicker);
        public int PhonePickerPage => m_PhonePickerPage;
        public int PhonePickerPageCount => m_PhonePickerTotalPages;
        internal bool CanScrollPhonePicker => m_PhonePickerShown && m_PhonePickerTotalPages > 1;
        public IReadOnlyList<string> OrderedItemIds => m_OrderedIds;

        public static bool IsHiddenFromHome(string demoId) =>
            string.Equals(demoId, LobbyId, StringComparison.Ordinal) ||
            string.Equals(demoId, HiddenPhoneAppsId, StringComparison.Ordinal) ||
            string.Equals(demoId, HiddenBrowserId, StringComparison.Ordinal);

        public static bool CanRemoveApp(string itemId) => CanReorderApp(itemId);

        public static bool IsSystemApp(string itemId) =>
            !string.IsNullOrEmpty(itemId) &&
            !itemId.StartsWith(PhoneAppPrefix, StringComparison.Ordinal) &&
            !SpatialFolderStore.IsFolderId(itemId) &&
            !string.Equals(itemId, AddPhoneAppId, StringComparison.Ordinal) &&
            !string.Equals(itemId, FolderAddItemId, StringComparison.Ordinal);

        public static bool IsSystemAppHidden(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
                return false;
            EnsureHiddenSystemAppsLoaded();
            return s_HiddenSystemApps.Contains(itemId);
        }

        public static void SetSystemAppHidden(string itemId, bool hidden)
        {
            if (string.IsNullOrEmpty(itemId))
                return;
            EnsureHiddenSystemAppsLoaded();
            var changed = hidden ? s_HiddenSystemApps.Add(itemId) : s_HiddenSystemApps.Remove(itemId);
            if (changed)
                SaveHiddenSystemApps();
        }

        public static void ReloadHiddenSystemAppsForTests()
        {
            s_HiddenSystemAppsLoaded = false;
            s_HiddenSystemApps.Clear();
            EnsureHiddenSystemAppsLoaded();
        }

        static void EnsureHiddenSystemAppsLoaded()
        {
            if (s_HiddenSystemAppsLoaded)
                return;
            s_HiddenSystemAppsLoaded = true;
            s_HiddenSystemApps.Clear();
            var raw = PlayerPrefs.GetString(k_HiddenSystemAppsPrefsKey, "");
            if (string.IsNullOrEmpty(raw))
                return;
            var parts = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < parts.Length; i++)
            {
                var id = parts[i].Trim();
                if (!string.IsNullOrEmpty(id))
                    s_HiddenSystemApps.Add(id);
            }
        }

        static void SaveHiddenSystemApps()
        {
            PlayerPrefs.SetString(k_HiddenSystemAppsPrefsKey, string.Join(",", s_HiddenSystemApps));
            PlayerPrefs.Save();
        }

        public static bool CanReorderApp(string itemId) =>
            !string.IsNullOrEmpty(itemId) &&
            !string.Equals(itemId, AddPhoneAppId, StringComparison.Ordinal) &&
            !string.Equals(itemId, FolderAddItemId, StringComparison.Ordinal);
        // Which page shows, from 0, and how many there are.
        public int Page => m_Page;
        public int PageCount => m_Pages;

        public static int PerPage(int rows) => PerPage(rows, k_Columns);
        public static int PerPage(int rows, int columns) => Mathf.Max(1, columns) * Mathf.Max(1, rows);

        // How many pages this many apps take, at rows a page.
        public static int Pages(int apps, int rows = k_Rows) => Pages(apps, rows, k_Columns);
        public static int Pages(int apps, int rows, int columns) => Mathf.Max(1, (apps + PerPage(rows, columns) - 1) / PerPage(rows, columns));

        // The page an app is on, by its place in the library (the lobby is 0).
        public static int PageOf(int index, int rows = k_Rows) => PageOf(index, rows, k_Columns);
        public static int PageOf(int index, int rows, int columns) => Mathf.Max(0, index) / PerPage(rows, columns);

        // The library's size in dp for this many apps: the grid, as many rows as a page holds at most,
        // and the tagline under it; with more than a page, the arrows beside the grid and the page
        // dots under it too (or in a compact bottom pager bar in vertical smartphone palm mode).
        public static Vector2 Size(int apps, int rows = k_Rows) => Size(apps, rows, k_Columns, portrait: false);

        public static Vector2 Size(int apps, int rows, int columns, bool portrait)
        {
            var paged = Pages(apps, rows, columns) > 1;
            var shown = paged ? Mathf.Max(1, rows) : Mathf.Max(1, (apps + columns - 1) / columns);
            var width = columns * k_CellWidth + (columns - 1) * k_Gap + 2f * k_Padding;
            var height = shown * k_CellHeight + (shown - 1) * k_Gap + k_Gap + k_TaglineHeight + 2f * k_Padding;
            if (paged)
            {
                if (portrait)
                {
                    height += k_PalmPagerRowHeight;
                }
                else
                {
                    width += 2f * (k_ArrowSize + k_Gap);
                    height += k_DotsHeight;
                }
            }
            return new Vector2(width, height);
        }

        // Where an app's cell goes, its middle from the library's middle, in dp: the same place on its
        // own page as the app that many pages before it.
        public static Vector2 CellPosition(int index, int apps, int rows = k_Rows) =>
            CellPosition(index, apps, rows, k_Columns, portrait: false);

        public static Vector2 CellPosition(int index, int apps, int rows, int columns, bool portrait)
        {
            var size = Size(apps, rows, columns, portrait);
            var slot = index % PerPage(rows, columns);
            var column = slot % columns;
            var row = slot / columns;
            var sideArrows = !portrait && Pages(apps, rows, columns) > 1 ? k_ArrowSize + k_Gap : 0f;
            var left = -size.x / 2f + k_Padding + sideArrows;
            var x = left + k_CellWidth / 2f + column * (k_CellWidth + k_Gap);
            var y = size.y / 2f - k_Padding - k_CellHeight / 2f - row * (k_CellHeight + k_Gap);
            return new Vector2(x, y);
        }

        // The tagline's middle: at the bottom, under the grid (and the page dots).
        public static Vector2 TaglinePosition(Vector2 size) => new(0f, -size.y / 2f + k_Padding + k_TaglineHeight / 2f);

        public static int HoneycombPages(int apps) => Mathf.Max(1, (apps + k_HoneycombPerPage - 1) / k_HoneycombPerPage);

        public static int HoneycombPageOf(int index) => Mathf.Max(0, index) / k_HoneycombPerPage;

        public static Vector2 HoneycombSize(int apps)
        {
            var paged = HoneycombPages(apps) > 1;
            var pageCount = paged ? k_HoneycombPerPage : Mathf.Max(1, apps);
            var counts = EnvironmentRowCounts(pageCount);
            var maxCols = 1;
            for (var i = 0; i < counts.Length; i++)
                maxCols = Mathf.Max(maxCols, counts[i]);
            var rowCount = Mathf.Max(1, counts.Length);
            var width = maxCols * k_CellWidth + (maxCols - 1) * k_Gap + 2f * k_Padding;
            var height = rowCount * k_CellHeight + (rowCount - 1) * k_Gap + k_Gap + k_TaglineHeight + 2f * k_Padding;
            if (paged)
            {
                width += 2f * (k_ArrowSize + k_Gap);
                height += k_DotsHeight;
            }
            return new Vector2(width, height);
        }

        public static Vector2 HoneycombCellPosition(int index, int apps)
        {
            var size = HoneycombSize(apps);
            var page = HoneycombPageOf(index);
            var pageCount = Mathf.Clamp(apps - page * k_HoneycombPerPage, 1, k_HoneycombPerPage);
            var slot = Mathf.Max(0, index) % k_HoneycombPerPage;
            var counts = EnvironmentRowCounts(pageCount);
            var rowStart = 0;
            for (var r = 0; r < counts.Length; r++)
            {
                var rowCols = counts[r];
                if (slot < rowStart + rowCols)
                {
                    var col = slot - rowStart;
                    var x = (col - (rowCols - 1) * 0.5f) * (k_CellWidth + k_Gap);
                    var y = size.y * 0.5f - k_Padding - k_CellHeight * 0.5f - r * (k_CellHeight + k_Gap);
                    return new Vector2(x, y);
                }
                rowStart += rowCols;
            }
            return Vector2.zero;
        }

        bool UseHoneycombApps => IsAppFolderOpen || m_AppFolderPickerMode || (!m_PortraitMode && !m_HasLibraryRowsOverride);
        int CurrentPerPage() => UseHoneycombApps ? k_HoneycombPerPage : PerPage(m_Rows, m_Columns);
        int CurrentPages(int apps) => UseHoneycombApps ? HoneycombPages(apps) : Pages(apps, m_Rows, m_Columns);
        int CurrentPageOf(int index) => UseHoneycombApps ? HoneycombPageOf(index) : PageOf(index, m_Rows, m_Columns);
        Vector2 CurrentPanelSize(int apps) => UseHoneycombApps ? HoneycombSize(apps) : Size(apps, m_Rows, m_Columns, m_PortraitMode);
        Vector2 CurrentCellPosition(int index, int apps) => UseHoneycombApps ? HoneycombCellPosition(index, apps) : CellPosition(index, apps, m_Rows, m_Columns, m_PortraitMode);

        public static int[] EnvironmentRowCounts(int totalCount)
        {
            if (totalCount <= 0)
                return Array.Empty<int>();
            if (totalCount == 13)
                return new[] { 4, 5, 4 };
            if (totalCount <= 4)
                return new[] { totalCount };
            if (totalCount <= 9)
            {
                var top = totalCount / 2;
                return new[] { top, totalCount - top };
            }
            if (totalCount <= 15)
            {
                var top = (totalCount - 1) / 3;
                var mid = Mathf.Min(5, totalCount - 2 * top);
                var bot = totalCount - top - mid;
                if (bot > 5)
                {
                    top++;
                    bot--;
                }
                return new[] { top, mid, bot };
            }
            var rowCount = (totalCount + 4) / 5;
            var rows = new int[rowCount];
            var remaining = totalCount;
            for (var r = 0; r < rowCount; r++)
            {
                var leftRows = rowCount - r;
                var take = (remaining + leftRows - 1) / leftRows;
                rows[r] = take;
                remaining -= take;
            }
            return rows;
        }

        public static Vector2 EnvironmentGridSize(int totalCount)
        {
            var counts = EnvironmentRowCounts(totalCount);
            if (counts.Length == 0)
                return new Vector2(k_EnvCellWidth + 2f * k_Padding, k_EnvCellHeight + 2f * k_Padding);
            var maxCols = 1;
            for (var i = 0; i < counts.Length; i++)
                maxCols = Mathf.Max(maxCols, counts[i]);
            var width = (maxCols - 1) * k_EnvColStep + k_EnvCellWidth + 2f * k_Padding;
            var height = (counts.Length - 1) * k_EnvRowStep + k_EnvCellHeight + 2f * k_Padding;
            return new Vector2(width, height);
        }

        public static Vector2 EnvironmentBubblePosition(int index, int totalCount)
        {
            var counts = EnvironmentRowCounts(totalCount);
            if (counts.Length == 0)
                return Vector2.zero;
            var clamped = Mathf.Clamp(index, 0, totalCount - 1);
            var rowStart = 0;
            for (var r = 0; r < counts.Length; r++)
            {
                var rowCols = counts[r];
                if (clamped < rowStart + rowCols)
                {
                    var col = clamped - rowStart;
                    var x = (col - (rowCols - 1) * 0.5f) * k_EnvColStep;
                    var y = ((counts.Length - 1) * 0.5f - r) * k_EnvRowStep;
                    return new Vector2(x, y);
                }
                rowStart += rowCols;
            }
            return Vector2.zero;
        }

        public static List<string> ApplySavedOrder(IReadOnlyList<string> defaultIds, string savedCsv)
        {
            var result = new List<string>();
            if (defaultIds == null || defaultIds.Count == 0)
                return result;

            var allowed = new HashSet<string>(defaultIds);
            var added = new HashSet<string>();
            if (!string.IsNullOrWhiteSpace(savedCsv))
            {
                var parts = savedCsv.Split(',');
                for (var i = 0; i < parts.Length; i++)
                {
                    var id = parts[i].Trim();
                    if (!string.IsNullOrEmpty(id) && allowed.Contains(id) && added.Add(id))
                        result.Add(id);
                }
            }
            for (var i = 0; i < defaultIds.Count; i++)
            {
                var id = defaultIds[i];
                if (!string.IsNullOrEmpty(id) && added.Add(id))
                    result.Add(id);
            }
            return result;
        }

        public static bool MoveItem(List<string> ids, int fromIndex, int delta)
        {
            if (ids == null || delta == 0 || fromIndex < 0 || fromIndex >= ids.Count)
                return false;
            var targetIndex = fromIndex + delta;
            if (targetIndex < 0 || targetIndex >= ids.Count)
                return false;
            var item = ids[fromIndex];
            ids.RemoveAt(fromIndex);
            ids.Insert(targetIndex, item);
            return true;
        }

        public static bool MoveItemToIndex(List<string> ids, int fromIndex, int toIndex)
        {
            if (ids == null || fromIndex < 0 || fromIndex >= ids.Count || toIndex < 0 || toIndex >= ids.Count || fromIndex == toIndex)
                return false;
            var item = ids[fromIndex];
            ids.RemoveAt(fromIndex);
            ids.Insert(toIndex, item);
            return true;
        }

        public static void ToggleReorderGlobal() => s_Instance?.ToggleReorderMode();

        public static void DismissGlobal()
        {
            if (s_Instance == null)
                return;
            if (s_Instance.IsEnvironmentsShown)
                s_Instance.ShowEnvironments(false);
            if (s_Instance.IsPhonePickerShown)
                s_Instance.ShowPhonePicker(false);
            if (s_Instance.IsShown)
                s_Instance.Show(false);
            if (s_Instance.m_Settings != null && s_Instance.m_Settings.IsOpen)
                s_Instance.m_Settings.Close();
        }

        public void ToggleReorderMode()
        {
            if (IsAppFolderOpen && !m_AppFolderPickerMode)
            {
                m_AppFolderManageMode = !m_AppFolderManageMode;
                if (!m_AppFolderManageMode)
                    ClearGrab();
                SyncTrashBar();
                RebuildLibrary(preservePage: true);
                return;
            }
            var next = !m_ReorderMode;
            SetReorderMode(next);
            if (next && !IsShown)
                Open();
        }

        void SetReorderMode(bool active)
        {
            if (m_ReorderMode == active)
                return;
            m_ReorderMode = active;
            m_ReorderSelectedId = null;
            if (!active)
                ClearGrab();
            if (m_ReorderButton != null)
                m_ReorderButton.Selected = active;
            SettingsPanelHub.NotifyReorderMode(active);
            ReorderModeChanged?.Invoke(active);
            SyncTrashBar();
            RefreshReorderUi();
            RefreshAppHeader();
            if (IsShown)
                UpdateTaglineVisual();
        }

        void Awake()
        {
            s_Instance = this;
            m_HasLibraryRowsOverride = LaunchOptions.GetInt("libraryRows", 0) > 0;
            m_Rows = Mathf.Clamp(LaunchOptions.GetInt("libraryRows", k_Rows), 1, 4);
            m_Columns = k_Columns;
            if (m_Settings != null)
            {
                m_Settings.OpenChanged += OnSettingsOpenChanged;
                m_Settings.PalmOpened += OnPalmOpened;
                m_Settings.PalmModeChanged += SetPortraitMode;
            }
            SettingsPanelHub.AppsRequested += Open;
            SettingsPanelHub.EnvironmentsRequested += OpenEnvironments;
            SettingsPanelHub.EnvironmentsToggleRequested += ToggleEnvironments;
            SettingsPanelHub.ReorderToggleRequested += ToggleReorderMode;
            SettingsPanelHub.TrashDropRequested += OnTrashDropRequested;
            PhoneAppShortcutStore.Changed += OnShortcutStoreChanged;
            SpatialFolderStore.Changed += OnSpatialFoldersChanged;
            AppLocalization.Changed += OnLanguageChanged;
            EnvironmentManager.IsolationChanged += OnEnvironmentStateChanged;
            EnvironmentManager.EnvironmentChanged += OnEnvironmentNameChanged;
            EnvironmentLibraryStore.Changed += OnEnvironmentLibraryChanged;
            PolyHavenService.DownloadProgressChanged += OnPolyHavenDownloadProgress;
            PolyHavenService.DownloadFinished += OnPolyHavenDownloadFinished;
            SettingsSummoner.AboveScrollHandler = TryRotaryTurn;
            ApplyBackgroundStyle();
            Layout();
        }

        void OnPalmOpened()
        {
            ShowEnvironments(false);
            ShowPhonePicker(false);
            m_OpenAppFolderId = null;
            m_AppFolderManageMode = false;
            m_AppFolderPickerMode = false;
            SetPortraitMode(true);
            Show(true);
        }

        // Switches dynamically between compact vertical smartphone layout (2x3 on open palm) and
        // full landscape VisionOS layout (3x2 when floating in space with zero opaque background).
        public void SetPortraitMode(bool portrait)
        {
            if (m_PortraitMode == portrait && m_Built)
            {
                ApplyBackgroundStyle();
                return;
            }
            m_PortraitMode = portrait;
            m_Columns = portrait ? k_PalmColumns : k_Columns;
            m_Rows = portrait ? k_PalmRows : Mathf.Clamp(LaunchOptions.GetInt("libraryRows", k_Rows), 1, 4);
            ApplyBackgroundStyle();
            Layout();
            if (m_Built)
                ReflowBuiltGrid();
        }

        void ApplyBackgroundStyle()
        {
            if (m_Root != null && m_Root.TryGetComponent<Image>(out var rootBg))
                rootBg.color = m_PortraitMode && !IsAppFolderOpen && !m_AppFolderPickerMode ? M3Theme.SurfaceContainer : Color.clear;
        }

        void EnsureTaglinePill(Vector2 panelSize)
        {
            if (m_Tagline == null || m_Root == null)
                return;
            if (m_TaglinePill == null)
            {
                m_TaglinePill = M3.Surface("Tagline Pill", m_Root, TaglinePosition(panelSize),
                    new Vector2(Mathf.Min(panelSize.x - 24f, 440f), 30f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull);
                m_TaglinePill.transform.SetSiblingIndex(m_Tagline.transform.GetSiblingIndex());
            }
            m_TaglinePill.rectTransform.anchoredPosition = TaglinePosition(panelSize);
            m_TaglinePill.rectTransform.sizeDelta = new Vector2(Mathf.Min(panelSize.x - 24f, 440f), 30f);
            UpdateTaglineVisual();
        }

        void UpdateTaglineVisual()
        {
            if (IsAppFolderOpen)
            {
                if (m_Tagline != null)
                {
                    if (m_AppFolderPickerMode)
                    {
                        m_Tagline.text = AppLocalization.Translate("Tocca le app per aggiungerle o rimuoverle dalla cartella");
                        m_Tagline.gameObject.SetActive(true);
                    }
                    else if (m_AppFolderManageMode)
                    {
                        m_Tagline.text = AppLocalization.Translate(m_IsGrabbing ? k_GrabPrompt : k_ReorderPrompt);
                        m_Tagline.gameObject.SetActive(true);
                    }
                    else
                    {
                        m_Tagline.text = "";
                        m_Tagline.gameObject.SetActive(false);
                    }
                }
                if (m_TaglinePill != null)
                    m_TaglinePill.gameObject.SetActive((m_AppFolderPickerMode || m_AppFolderManageMode) && !m_PortraitMode);
                return;
            }

            if (m_Tagline != null)
            {
                m_Tagline.text = m_ReorderMode
                    ? AppLocalization.Translate(m_IsGrabbing ? k_GrabPrompt : k_ReorderPrompt)
                    : "";
                m_Tagline.gameObject.SetActive(m_ReorderMode);
            }
            if (m_TaglinePill != null)
                m_TaglinePill.gameObject.SetActive(m_ReorderMode && !m_PortraitMode);
        }

        // Sizes the surface and places the tagline for the catalog's apps at the current grid shape.
        void Layout()
        {
            if (m_EnvironmentsShown)
            {
                var envSize = CurrentEnvironmentPanelSize();
                if (m_Root != null)
                    m_Root.sizeDelta = envSize;
                if (m_EnvironmentsGrid != null)
                    m_EnvironmentsGrid.sizeDelta = envSize;
                return;
            }
            if (m_PhonePickerShown)
            {
                var pickerSize = CurrentPhonePickerPanelSize();
                if (m_Root != null)
                    m_Root.sizeDelta = pickerSize;
                if (m_PhonePickerGrid != null)
                    m_PhonePickerGrid.sizeDelta = pickerSize;
                return;
            }
            LayoutForCount(TotalAppCount());
        }

        int TotalEnvironmentBubbleCount
        {
            get
            {
                var folders = SpatialFolderStore.GetFolders(SpatialFolderScope.Environments);
                var visibleRoot = folders.Count;
                var entries = EnvironmentLibraryStore.Entries;
                for (var i = 0; i < entries.Count; i++)
                {
                    if (!SpatialFolderStore.IsItemInAnyFolder(SpatialFolderScope.Environments, entries[i].Id))
                        visibleRoot++;
                }
                return visibleRoot + 2;
            }
        }

        void LayoutForCount(int apps)
        {
            if (m_Demos == null || m_Demos.Catalog == null || m_Root == null)
                return;
            var size = CurrentPanelSize(apps);
            m_Root.sizeDelta = size;
            if (m_Grid != null)
                m_Grid.sizeDelta = size;
            if (m_Tagline != null)
            {
                m_Tagline.rectTransform.anchoredPosition = TaglinePosition(size);
                m_Tagline.rectTransform.sizeDelta = new Vector2(size.x - 36f, k_TaglineHeight);
                EnsureTaglinePill(size);
            }
            PositionAppHeader(size);
        }

        int TotalAppCount()
        {
            BuildAllAppsCatalog(out var allById, out var defaultAppIds);
            if (IsAppFolderOpen)
            {
                var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, m_OpenAppFolderId);
                if (folder != null)
                {
                    if (m_AppFolderPickerMode)
                        return Mathf.Max(1, defaultAppIds.Count);
                    var count = 0;
                    for (var i = 0; i < folder.ItemIds.Count; i++)
                    {
                        if (allById.ContainsKey(folder.ItemIds[i]))
                            count++;
                    }
                    return Mathf.Max(1, count + 1);
                }
            }

            var folders = SpatialFolderStore.GetFolders(SpatialFolderScope.Apps);
            var rootCount = folders.Count;
            for (var i = 0; i < defaultAppIds.Count; i++)
            {
                if (!SpatialFolderStore.IsItemInAnyFolder(SpatialFolderScope.Apps, defaultAppIds[i]))
                    rootCount++;
            }
            return Mathf.Max(1, rootCount + 1);
        }

        void ReflowBuiltGrid()
        {
            if (m_Demos == null || m_Demos.Catalog == null)
                return;
            var apps = Mathf.Max(1, m_Cells.Count);
            m_Pages = CurrentPages(apps);
            for (var i = 0; i < m_Cells.Count; i++)
            {
                if (m_Cells[i] != null)
                    ((RectTransform)m_Cells[i].transform).anchoredPosition = CurrentCellPosition(i, apps);
            }
            RebuildPaging(apps);
            UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
            ShowPage(CurrentPageOf(RunningIndex()));
        }

        void OnDestroy()
        {
            if (s_Instance == this)
                s_Instance = null;
            if (m_Settings != null)
            {
                m_Settings.OpenChanged -= OnSettingsOpenChanged;
                m_Settings.PalmOpened -= OnPalmOpened;
                m_Settings.PalmModeChanged -= SetPortraitMode;
            }
            SettingsPanelHub.AppsRequested -= Open;
            SettingsPanelHub.EnvironmentsRequested -= OpenEnvironments;
            SettingsPanelHub.EnvironmentsToggleRequested -= ToggleEnvironments;
            SettingsPanelHub.ReorderToggleRequested -= ToggleReorderMode;
            SettingsPanelHub.TrashDropRequested -= OnTrashDropRequested;
            SettingsPanelHub.NotifyTrashBarActive(false);
            PhoneAppShortcutStore.Changed -= OnShortcutStoreChanged;
            SpatialFolderStore.Changed -= OnSpatialFoldersChanged;
            AppLocalization.Changed -= OnLanguageChanged;
            EnvironmentManager.IsolationChanged -= OnEnvironmentStateChanged;
            EnvironmentManager.EnvironmentChanged -= OnEnvironmentNameChanged;
            EnvironmentLibraryStore.Changed -= OnEnvironmentLibraryChanged;
            PolyHavenService.DownloadProgressChanged -= OnPolyHavenDownloadProgress;
            PolyHavenService.DownloadFinished -= OnPolyHavenDownloadFinished;
            if (SettingsSummoner.AboveScrollHandler == TryRotaryTurn)
                SettingsSummoner.AboveScrollHandler = null;
            SettingsPanelHub.NotifyReorderMode(false);
            SettingsPanelHub.NotifyEnvironmentsOpen(false);
            if (m_SearchKeyboard != null)
            {
                m_SearchKeyboard.Hide();
                Destroy(m_SearchKeyboard.gameObject);
                m_SearchKeyboard = null;
            }
            if (m_FolderRenameKeyboard != null)
            {
                m_FolderRenameKeyboard.Hide();
                Destroy(m_FolderRenameKeyboard.gameObject);
                m_FolderRenameKeyboard = null;
            }
            if (m_OutgoingGhost != null)
            {
                DestroySafe(m_OutgoingGhost);
                m_OutgoingGhost = null;
            }
            m_EnvThumbImages.Clear();
            m_EnvProgressLabels.Clear();
            m_EnvProgressBadges.Clear();
            m_EnvDownloadedBadges.Clear();
            m_PhonePickerIcons.Clear();
            m_PhonePickerIconPngs.Clear();
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_PhoneAppHost != null)
            {
                try { m_PhoneAppHost.Call("dispose"); }
                catch (Exception) { }
                m_PhoneAppHost.Dispose();
                m_PhoneAppHost = null;
            }
#endif
        }

        static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj == null)
                return;
            if (Application.isPlaying)
                Destroy(obj);
            else
                DestroyImmediate(obj);
        }

        void OnShortcutStoreChanged()
        {
            if (m_PhonePickerShown)
            {
                m_HomeLibraryDirty = true;
                RefreshPhonePickerSelection();
                return;
            }
            if (m_Built)
                RebuildLibrary(preservePage: true);
        }

        void OnSpatialFoldersChanged(SpatialFolderScope scope)
        {
            if (m_SuppressFolderChangeRebuild)
                return;
            if (scope == SpatialFolderScope.Apps && m_Built && !m_EnvironmentsShown && !m_PhonePickerShown)
            {
                RebuildLibrary(preservePage: true);
            }
            else if (scope == SpatialFolderScope.Environments && m_EnvironmentsShown &&
                     (m_EnvMode == EnvPickerMode.MyEnvironments || m_EnvMode == EnvPickerMode.FolderView || m_EnvMode == EnvPickerMode.FolderPicker))
            {
                RebuildEnvironmentsGrid();
            }
        }

        void OnLanguageChanged(AppLanguage _)
        {
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
            else if (m_PhonePickerShown)
                RebuildPhonePickerGrid();
            else if (m_Built)
                RebuildLibrary(preservePage: true);
        }

        bool TryRotaryTurn(GameObject target, float deltaMeters)
        {
            if (target == null || m_Root == null || !target.transform.IsChildOf(m_Root))
                return false;
            var dir = deltaMeters > 0.02f ? 1 : (deltaMeters < -0.02f ? -1 : 0);
            if (dir == 0)
                return false;

            if (IsPhonePickerShown && m_PhonePickerTotalPages > 1)
            {
                var nextPicker = m_PhonePickerPage + dir;
                if (nextPicker < 0 || nextPicker >= m_PhonePickerTotalPages)
                    return false;
                if (Time.unscaledTime - m_LastRotaryTurn < 0.28f)
                    return true;
                m_LastRotaryTurn = Time.unscaledTime;
                TurnPhonePicker(dir);
                return true;
            }

            if (IsEnvironmentsShown && m_EnvTotalPages > 1)
            {
                var nextEnv = CurrentEnvPage + dir;
                if (nextEnv < 0 || nextEnv >= m_EnvTotalPages)
                    return false;
                if (Time.unscaledTime - m_LastRotaryTurn < 0.28f)
                    return true;
                m_LastRotaryTurn = Time.unscaledTime;
                TurnEnvironments(dir);
                return true;
            }

            if (!IsShown || m_Pages <= 1)
                return false;
            var next = m_Page + dir;
            if (next < 0 || next >= m_Pages)
                return false;
            if (Time.unscaledTime - m_LastRotaryTurn < 0.28f)
                return true;
            m_LastRotaryTurn = Time.unscaledTime;
            Turn(dir);
            return true;
        }

        // The Apps button.
        public void Toggle() => Show(!IsShown);

        public void Show(bool show)
        {
            if (show)
            {
                var wasSubViewShown = m_EnvironmentsShown || m_PhonePickerShown;
                var wasRootShown = m_Root != null && M3Fade.IsShown(m_Root.gameObject);
                var prevPanelSize = m_Root != null ? m_Root.sizeDelta : Vector2.zero;

                m_EnvironmentsShown = false;
                m_PhonePickerShown = false;
                if (wasSubViewShown && m_EnvironmentsGrid != null && m_EnvironmentsGrid.gameObject.activeSelf)
                    DetachOutgoingEphemeral(ref m_EnvironmentsGrid, GridTransitionKind.SwitchView);
                else if (m_EnvironmentsGrid != null)
                    m_EnvironmentsGrid.gameObject.SetActive(false);

                if (wasSubViewShown && m_PhonePickerGrid != null && m_PhonePickerGrid.gameObject.activeSelf)
                    DetachOutgoingEphemeral(ref m_PhonePickerGrid, GridTransitionKind.SwitchView);
                else if (m_PhonePickerGrid != null)
                    m_PhonePickerGrid.gameObject.SetActive(false);

                m_SearchKeyboard?.Hide();
                m_FolderRenameKeyboard?.Hide();
                SettingsPanelHub.NotifyEnvironmentsOpen(false);
                var hadShown = IsShown;
                var transition = wasSubViewShown
                    ? GridTransitionKind.SwitchView
                    : (!wasRootShown ? GridTransitionKind.Open : GridTransitionKind.None);

                ApplyBackgroundStyle();
                if (!m_Built || wasSubViewShown || m_HomeLibraryDirty)
                {
                    m_HomeLibraryDirty = false;
                    m_NextAppsTransition = transition;
                    RebuildLibrary(preservePage: false);
                }
                else if (transition != GridTransitionKind.None)
                {
                    Layout();
                    if (m_Grid != null)
                    {
                        m_Grid.gameObject.SetActive(true);
                        RestoreViewTransform(m_Grid);
                        StartIncomingAnimation(m_Grid, CollectActiveCellsForApps(), transition, prevPanelSize, m_Root.sizeDelta);
                    }
                }
                if (m_Grid != null)
                {
                    m_Grid.gameObject.SetActive(true);
                    RestoreViewTransform(m_Grid);
                }
                Layout();
                if (!hadShown)
                {
                    m_ShownAt = Time.unscaledTime;
                    ShowPage(CurrentPageOf(RunningIndex()));
                }
                M3Fade.SetShown(m_Root.gameObject, true);
                UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
                if (m_AppsButton != null)
                    m_AppsButton.Selected = true;
                UpdateTaglineVisual();
                MarkRunning();
                RefreshReorderUi();
                RefreshAppHeader();
                SyncTrashBar();
                if (transition != GridTransitionKind.None && m_Grid != null && !m_AnimActive)
                    StartIncomingAnimation(m_Grid, CollectActiveCellsForApps(), transition, prevPanelSize, m_Root.sizeDelta);
                if (wasSubViewShown || !hadShown)
                    m_Settings?.RefreshPlacement();
                return;
            }

            ClearGrab();
            m_OpenAppFolderId = null;
            m_AppFolderManageMode = false;
            m_AppFolderPickerMode = false;
            m_FolderRenameKeyboard?.Hide();
            HideAppHeader();
            SyncTrashBar();

            if (m_EnvironmentsShown || m_PhonePickerShown)
            {
                if (m_Grid != null)
                    m_Grid.gameObject.SetActive(false);
            }
            else if (m_Root != null)
            {
                StartCloseAnimation(m_Grid);
                M3Fade.Hide(m_Root.gameObject, () =>
                {
                    if (!IsShown && m_Grid != null)
                    {
                        RestoreViewTransform(m_Grid);
                        m_Grid.gameObject.SetActive(false);
                    }
                });
            }
            else if (m_Grid != null)
            {
                m_Grid.gameObject.SetActive(false);
            }
            if (m_AppsButton != null)
                m_AppsButton.Selected = false;
            if (m_ReorderMode)
                SetReorderMode(false);
        }

        // The Ambienti button: hides the apps grid and presents all environments in circular visionOS bubbles.
        public void OpenEnvironments()
        {
            if (m_Settings != null)
                m_Settings.Open();
            ShowEnvironments(true);
        }

        public void ToggleEnvironments() => ShowEnvironments(!IsEnvironmentsShown);

        public void ShowEnvironments(bool show)
        {
            if (m_Root == null)
                return;
            if (show)
            {
                var wasRootShown = M3Fade.IsShown(m_Root.gameObject);
                var hadAppsShown = IsShown && m_Grid != null && m_Grid.gameObject.activeSelf;
                var hadPickerShown = m_PhonePickerShown && m_PhonePickerGrid != null && m_PhonePickerGrid.gameObject.activeSelf;

                if (m_ReorderMode)
                    SetReorderMode(false);
                ClearGrab();
                HideAppHeader();
                SyncTrashBar();
                m_FolderRenameKeyboard?.Hide();
                m_PhonePickerShown = false;
                if (hadPickerShown)
                    DetachOutgoingEphemeral(ref m_PhonePickerGrid, GridTransitionKind.SwitchView);
                else if (m_PhonePickerGrid != null)
                    m_PhonePickerGrid.gameObject.SetActive(false);

                if (hadAppsShown && Application.isPlaying)
                    BeginOutgoingPersistent(m_Grid, GridTransitionKind.SwitchView);
                else if (m_Grid != null)
                    m_Grid.gameObject.SetActive(false);

                if (m_Tagline != null)
                    m_Tagline.gameObject.SetActive(false);
                if (m_TaglinePill != null)
                    m_TaglinePill.gameObject.SetActive(false);
                if (m_AppsButton != null)
                    m_AppsButton.Selected = false;
                if (m_Root.TryGetComponent<Image>(out var rootBg))
                    rootBg.color = Color.clear;

                var wasOpen = IsEnvironmentsShown;
                if (!wasOpen)
                {
                    m_EnvShownAt = Time.unscaledTime;
                    m_EnvManageMode = false;
                    m_EnvFolderManageMode = false;
                    m_OpenEnvFolderId = null;
                    m_EnvMode = EnvPickerMode.MyEnvironments;
                    m_PendingCinemaEnvIndex = -1;
                }
                if (m_Root != null && !m_Root.TryGetComponent<AppLibraryScrollTarget>(out _))
                    m_Root.gameObject.AddComponent<AppLibraryScrollTarget>().Initialize(this);

                CoolingConfirmWindow.EnsureInstance(this);
                m_EnvironmentsShown = true;
                m_NextEnvTransition = (hadAppsShown || hadPickerShown)
                    ? GridTransitionKind.SwitchView
                    : (!wasRootShown ? GridTransitionKind.Open : GridTransitionKind.None);
                RebuildEnvironmentsGrid();
                if (m_EnvironmentsGrid != null)
                    m_EnvironmentsGrid.gameObject.SetActive(true);
                M3Fade.SetShown(m_Root.gameObject, true);
                UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
                RefreshEnvironmentSelection();
                m_Settings?.RefreshPlacement();
                SettingsPanelHub.NotifyEnvironmentsOpen(true);
                SyncTrashBar();
                return;
            }

            ClearGrab();
            var wasShown = m_EnvironmentsShown;
            m_EnvironmentsShown = false;
            m_EnvManageMode = false;
            m_EnvFolderManageMode = false;
            m_OpenEnvFolderId = null;
            m_SearchKeyboard?.Hide();
            m_FolderRenameKeyboard?.Hide();
            SyncTrashBar();
            if (wasShown && (m_Grid == null || !m_Grid.gameObject.activeSelf) && !m_PhonePickerShown && m_Root != null)
            {
                StartCloseAnimation(m_EnvironmentsGrid);
                M3Fade.Hide(m_Root.gameObject, () =>
                {
                    if (!m_EnvironmentsShown && m_EnvironmentsGrid != null)
                    {
                        RestoreViewTransform(m_EnvironmentsGrid);
                        m_EnvironmentsGrid.gameObject.SetActive(false);
                    }
                });
            }
            else if (m_EnvironmentsGrid != null)
            {
                m_EnvironmentsGrid.gameObject.SetActive(false);
            }
            SettingsPanelHub.NotifyEnvironmentsOpen(false);
        }

        void OnEnvironmentStateChanged(bool _) => RefreshEnvironmentSelection();

        void OnEnvironmentNameChanged(string _) => RefreshEnvironmentSelection();

        // The settings panel, opened in front of the user, with the library showing: how the lobby
        // greets the user (LobbyFlow).
        public void Open()
        {
            if (m_Settings != null)
                m_Settings.Open();
            Show(true);
        }

        // Closed with the panel, so it opens next time as the panel alone.
        void OnSettingsOpenChanged(bool open)
        {
            if (!open)
            {
                ClearGrab();
                m_OpenAppFolderId = null;
                m_AppFolderManageMode = false;
                m_AppFolderPickerMode = false;
                m_OpenEnvFolderId = null;
                m_EnvFolderManageMode = false;
                m_EnvManageMode = false;
                m_FolderRenameKeyboard?.Hide();
                if (m_ReorderMode)
                    SetReorderMode(false);
                SyncTrashBar();
                if (m_PhonePickerShown)
                    ShowPhonePicker(false);
                if (m_EnvironmentsShown)
                    ShowEnvironments(false);
                if (IsShown)
                    Show(false);
            }
        }

        void PickItem(LibraryItem item)
        {
            if (item.IsFolderPickerItem)
            {
                if (Time.unscaledTime - m_FolderOpenedAt < k_FolderPickGuardSeconds)
                    return;
                ToggleAppInOpenFolder(item.ItemId);
                return;
            }
            if (item.IsFolderAddButton)
            {
                if (Time.unscaledTime - m_FolderOpenedAt < k_FolderPickGuardSeconds)
                    return;
                OpenAppFolderPicker(m_OpenAppFolderId);
                return;
            }
            if (item.ItemId == AddPhoneAppId)
            {
                if (m_IsGrabbing)
                {
                    if (m_GrabHoveredTrash)
                        DeleteGrabbedItem();
                    else
                        DropGrabbedItem();
                    return;
                }
                if (m_ReorderMode)
                    return;
                if (Time.unscaledTime - m_ShownAt < k_PickGuardSeconds)
                {
                    Debug.Log($"[Demos] Ignored a pick of {item.Title} {Time.unscaledTime - m_ShownAt:F2} s after the library appeared");
                    return;
                }
                ShowPhonePicker(true);
                return;
            }
            if (m_ReorderMode || (IsAppFolderOpen && m_AppFolderManageMode))
            {
                if (m_IsGrabbing)
                {
                    if (m_GrabHoveredTrash)
                        DeleteGrabbedItem();
                    else
                        DropGrabbedItem();
                }
                else
                {
                    HandleReorderTileClick(item.ItemId);
                }
                return;
            }
            if (item.IsFolder)
            {
                if (Time.unscaledTime - m_ShownAt < k_PickGuardSeconds)
                {
                    Debug.Log($"[Demos] Ignored folder open {item.Title} {Time.unscaledTime - m_ShownAt:F2} s after the library appeared");
                    return;
                }
                var cellPos = FindTilePosition(item.ItemId);
                OpenAppFolder(item.Folder.Id, cellPos);
                return;
            }
            var guardSince = IsAppFolderOpen ? m_FolderOpenedAt : m_ShownAt;
            var guardDuration = IsAppFolderOpen ? k_FolderPickGuardSeconds : k_PickGuardSeconds;
            if (item.ItemId == MediaAppId)
            {
                if (Time.unscaledTime - guardSince < guardDuration)
                {
                    Debug.Log($"[Demos] Ignored a pick of {item.Title} {Time.unscaledTime - guardSince:F2} s after the library appeared");
                    return;
                }
                Show(false);
                if (m_Settings != null)
                    m_Settings.Close();
                SettingsPanelHub.OpenMediaPanel();
                return;
            }
            if (item.PhoneApp.HasValue)
            {
                PickPhoneApp(item.PhoneApp.Value);
                return;
            }
            Pick(item.Entry);
        }

        void PickPhoneApp(StarredPhoneApp app)
        {
            var guardSince = IsAppFolderOpen ? m_FolderOpenedAt : m_ShownAt;
            var guardDuration = IsAppFolderOpen ? k_FolderPickGuardSeconds : k_PickGuardSeconds;
            if (Time.unscaledTime - guardSince < guardDuration)
            {
                Debug.Log($"[Demos] Ignored a pick of {app.Label} {Time.unscaledTime - guardSince:F2} s after the library appeared");
                return;
            }
            Show(false);
            if (m_Settings != null)
                m_Settings.Close();

            Debug.Log($"[Demos] Picked starred phone app {app.Label} ({app.PackageName}) in the app library");
            PhoneAppShortcutStore.LaunchStarredApp(m_Demos, app);
        }

        DemoCatalog.Entry FindDemoById(string id)
        {
            if (m_Demos == null || m_Demos.Catalog == null)
                return null;
            var demos = m_Demos.Catalog.Demos;
            for (var i = 0; i < demos.Count; i++)
            {
                if (demos[i] != null && demos[i].Id == id)
                    return demos[i];
            }
            return null;
        }

        void Pick(DemoCatalog.Entry entry)
        {
            var title = entry != null ? entry.Title : m_LobbyTitle;
            var guardSince = IsAppFolderOpen ? m_FolderOpenedAt : m_ShownAt;
            var guardDuration = IsAppFolderOpen ? k_FolderPickGuardSeconds : k_PickGuardSeconds;
            if (Time.unscaledTime - guardSince < guardDuration)
            {
                Debug.Log($"[Demos] Ignored a pick of {title} {Time.unscaledTime - guardSince:F2} s after the library appeared");
                return;
            }
            Show(false);
            if (m_Settings != null)
                m_Settings.Close();
            if (entry == null)
            {
                if (m_Demos.IsRunning(null))
                {
                    Debug.Log($"[Demos] Picked {title} in the app library: already in lobby");
                    return;
                }
                Debug.Log($"[Demos] Picked {title} in the app library");
                m_Demos.ExitToLobby();
                return;
            }
            Debug.Log($"[Demos] Picked {title} in the app library");
            m_Demos.Enter(entry);
        }

        bool IsItemIdRunning(string itemId, IReadOnlyDictionary<string, LibraryItem> catalogById = null)
        {
            if (string.IsNullOrEmpty(itemId) || itemId == AddPhoneAppId || itemId == FolderAddItemId)
                return false;
            if (itemId == MediaAppId)
                return MediaControllerWindow.IsShownGlobal;
            if (itemId.StartsWith(PhoneAppPrefix, StringComparison.Ordinal))
            {
                var pkg = itemId.Substring(PhoneAppPrefix.Length);
                return PhoneAppShortcutStore.IsPackageOpenHandler != null &&
                       PhoneAppShortcutStore.IsPackageOpenHandler(pkg);
            }
            if (m_Demos == null)
                return false;
            if (catalogById != null && catalogById.TryGetValue(itemId, out var li) && li.Entry != null)
                return m_Demos.IsRunning(li.Entry);
            var entry = FindDemoById(itemId);
            return entry != null && m_Demos.IsRunning(entry);
        }

        void MarkRunning()
        {
            foreach (var tile in m_Tiles)
            {
                if (tile.Item.ItemId == AddPhoneAppId || tile.Item.ItemId == FolderAddItemId || tile.Item.IsFolderPickerItem)
                {
                    if (tile.Running != null)
                        tile.Running.SetActive(false);
                    continue;
                }
                var isRunning = false;
                if (tile.Item.IsFolder)
                {
                    var items = tile.Item.Folder.ItemIds;
                    for (var i = 0; i < items.Count; i++)
                    {
                        if (IsItemIdRunning(items[i]))
                        {
                            isRunning = true;
                            break;
                        }
                    }
                }
                else
                {
                    isRunning = IsItemIdRunning(tile.Item.ItemId);
                }
                if (tile.Running != null)
                    tile.Running.SetActive(isRunning);
            }
        }

        // The running app's place in the library, matching the ordered tile list.
        int RunningIndex()
        {
            var current = m_Demos != null ? m_Demos.Current : null;
            if (current == null)
                return 0;
            for (var i = 0; i < m_Tiles.Count; i++)
            {
                var item = m_Tiles[i].Item;
                if (item.IsFolder && item.Folder.ItemIds.Contains(current.Id))
                    return i;
                if (CanReorderApp(item.ItemId) &&
                    !item.PhoneApp.HasValue &&
                    item.ItemId != MediaAppId &&
                    item.Entry == current)
                    return i;
            }
            return 0;
        }

        public SpatialFolder CreateAppFolder(string name = null, IEnumerable<string> initialItems = null, bool openPicker = true)
        {
            m_SuppressFolderChangeRebuild = true;
            var folder = SpatialFolderStore.CreateFolder(SpatialFolderScope.Apps, name, initialItems);
            m_SuppressFolderChangeRebuild = false;
            if (folder == null)
                return null;

            if (openPicker)
            {
                m_OpenAppFolderId = folder.Id;
                m_AppFolderManageMode = false;
                m_AppFolderPickerMode = true;
                m_FolderOpenedAt = Time.unscaledTime;
                m_NextAppsTransition = GridTransitionKind.FolderOpen;
                m_PendingAppFolderOrigin = Vector2.zero;
                if (!m_EnvironmentsShown && !m_PhonePickerShown)
                    RebuildLibrary(preservePage: false);
            }
            else if (m_Built && !m_EnvironmentsShown && !m_PhonePickerShown)
            {
                RebuildLibrary(preservePage: true);
            }
            return folder;
        }

        public void OpenAppFolder(string folderId, Vector2? originPos = null)
        {
            var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, folderId);
            if (folder == null)
                return;
            ClearGrab();
            if (m_ReorderMode)
                SetReorderMode(false);
            m_OpenAppFolderId = folder.Id;
            m_AppFolderManageMode = false;
            m_AppFolderPickerMode = false;
            m_FolderOpenedAt = Time.unscaledTime;
            m_FolderRenameKeyboard?.Hide();
            m_NextAppsTransition = GridTransitionKind.FolderOpen;
            m_PendingAppFolderOrigin = originPos ?? FindTilePosition(folder.Id);
            SyncTrashBar();
            if (!m_EnvironmentsShown && !m_PhonePickerShown)
                RebuildLibrary(preservePage: false);
        }

        public void CloseAppFolder()
        {
            if (string.IsNullOrEmpty(m_OpenAppFolderId))
                return;
            ClearGrab();
            m_OpenAppFolderId = null;
            m_AppFolderManageMode = false;
            m_AppFolderPickerMode = false;
            m_ReorderSelectedId = null;
            m_FolderRenameKeyboard?.Hide();
            m_NextAppsTransition = GridTransitionKind.FolderClose;
            SyncTrashBar();
            if (!m_EnvironmentsShown && !m_PhonePickerShown)
                RebuildLibrary(preservePage: false);
        }

        public void OpenAppFolderPicker(string folderId)
        {
            var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, folderId);
            if (folder == null)
                return;
            m_OpenAppFolderId = folder.Id;
            m_AppFolderManageMode = false;
            m_AppFolderPickerMode = true;
            m_FolderOpenedAt = Time.unscaledTime;
            m_NextAppsTransition = GridTransitionKind.SwitchView;
            if (!m_EnvironmentsShown && !m_PhonePickerShown)
                RebuildLibrary(preservePage: false);
        }

        public void CloseAppFolderPicker()
        {
            if (!m_AppFolderPickerMode)
                return;
            m_AppFolderPickerMode = false;
            m_FolderOpenedAt = Time.unscaledTime;
            m_NextAppsTransition = GridTransitionKind.SwitchView;
            if (!m_EnvironmentsShown && !m_PhonePickerShown)
                RebuildLibrary(preservePage: false);
        }

        public bool DeleteAppFolder(string folderId)
        {
            m_SuppressFolderChangeRebuild = true;
            var deleted = SpatialFolderStore.DeleteFolder(SpatialFolderScope.Apps, folderId);
            m_SuppressFolderChangeRebuild = false;
            if (!deleted)
                return false;
            if (string.Equals(m_OpenAppFolderId, folderId, StringComparison.Ordinal))
            {
                m_OpenAppFolderId = null;
                m_AppFolderManageMode = false;
                m_AppFolderPickerMode = false;
                m_NextAppsTransition = GridTransitionKind.FolderClose;
            }
            if (m_Built && !m_EnvironmentsShown && !m_PhonePickerShown)
                RebuildLibrary(preservePage: false);
            return true;
        }

        void ToggleAppInOpenFolder(string itemId)
        {
            if (string.IsNullOrEmpty(m_OpenAppFolderId))
                return;
            m_SuppressFolderChangeRebuild = true;
            var added = SpatialFolderStore.ToggleItemInFolder(SpatialFolderScope.Apps, m_OpenAppFolderId, itemId);
            m_SuppressFolderChangeRebuild = false;
            for (var i = 0; i < m_Tiles.Count; i++)
            {
                if (m_Tiles[i].Item.ItemId == itemId && m_Tiles[i].FolderAddedBadge != null)
                    m_Tiles[i].FolderAddedBadge.SetActive(added);
            }
        }

        // Catalog demos (excluding Lobby & hidden PhoneApps hub), Media Player, starred phone apps
        // in user-saved order, plus '+' ("Aggiungi") pinned cleanly at the very end.
        public void Build()
        {
            if (m_Built)
                return;
            RebuildLibrary(preservePage: false);
        }

        void BuildAllAppsCatalog(out Dictionary<string, LibraryItem> byId, out List<string> defaultAppIds,
            bool includeHiddenSystemApps = false)
        {
            byId = new Dictionary<string, LibraryItem>();
            defaultAppIds = new List<string>();
            if (m_Demos == null || m_Demos.Catalog == null)
                return;

            var demos = m_Demos.Catalog.Demos;
            for (var i = 0; i < demos.Count; i++)
            {
                var d = demos[i];
                if (d == null || string.IsNullOrEmpty(d.Id) || IsHiddenFromHome(d.Id) || byId.ContainsKey(d.Id))
                    continue;
                if (!includeHiddenSystemApps && IsSystemAppHidden(d.Id))
                    continue;
                defaultAppIds.Add(d.Id);
                byId[d.Id] = new LibraryItem
                {
                    ItemId = d.Id,
                    Entry = d,
                    Title = d.Title,
                    Tagline = d.Tagline,
                    Icon = d.Icon,
                    Tint = d.Tint,
                };
            }

            if (!byId.ContainsKey(MediaAppId) && (includeHiddenSystemApps || !IsSystemAppHidden(MediaAppId)))
            {
                defaultAppIds.Add(MediaAppId);
                byId[MediaAppId] = new LibraryItem
                {
                    ItemId = MediaAppId,
                    Title = "Media",
                    Tagline = "Controlla musica e video in riproduzione",
                    Icon = "music_note",
                    Tint = new Color(0.86f, 0.24f, 0.44f, 1f),
                };
            }

            var starred = PhoneAppShortcutStore.Starred;
            for (var i = 0; i < starred.Count; i++)
            {
                var app = starred[i];
                if (string.IsNullOrEmpty(app.PackageName) || byId.ContainsKey(app.ItemId))
                    continue;
                defaultAppIds.Add(app.ItemId);
                byId[app.ItemId] = new LibraryItem
                {
                    ItemId = app.ItemId,
                    PhoneApp = app,
                    Title = app.Label,
                    Tagline = $"Apri {app.Label} dal telefono",
                    Icon = "smartphone",
                    Tint = app.Tint,
                    CustomIcon = PhoneAppShortcutStore.GetIcon(app.PackageName),
                };
            }
        }

        void RebuildLibrary(bool preservePage)
        {
            if (m_Demos == null || m_Demos.Catalog == null)
                return;
            var prevPage = m_Page;
            var prevPanelSize = m_Root != null ? m_Root.sizeDelta : Vector2.zero;
            var transition = m_NextAppsTransition;
            m_NextAppsTransition = GridTransitionKind.None;
            var originPos = m_PendingAppFolderOrigin;
            m_PendingAppFolderOrigin = null;

            if (transition != GridTransitionKind.None && m_Grid != null && m_Grid.gameObject.activeSelf &&
                Application.isPlaying && m_Root != null && m_Root.gameObject.activeInHierarchy)
            {
                DetachOutgoingAppSnapshot(transition);
            }

            m_Built = true;
            m_HomeLibraryDirty = false;
            for (var i = 0; i < m_Cells.Count; i++)
                DestroySafe(m_Cells[i]);
            m_Cells.Clear();
            m_Tiles.Clear();

            BuildAllAppsCatalog(out var allById, out var defaultAppIds);

            SpatialFolder openFolder = null;
            if (!string.IsNullOrEmpty(m_OpenAppFolderId))
            {
                openFolder = SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, m_OpenAppFolderId);
                if (openFolder == null)
                {
                    m_OpenAppFolderId = null;
                    m_AppFolderManageMode = false;
                    m_AppFolderPickerMode = false;
                }
            }

            ApplyBackgroundStyle();
            m_OrderedIds.Clear();

            if (openFolder != null && m_AppFolderPickerMode)
            {
                var allOrdered = ApplySavedOrder(defaultAppIds, PlayerPrefs.GetString(k_OrderPrefsKey, ""));
                for (var i = 0; i < allOrdered.Count; i++)
                {
                    var id = allOrdered[i];
                    if (allById.TryGetValue(id, out var li))
                        m_OrderedIds.Add(id);
                }
                var total = Mathf.Max(1, m_OrderedIds.Count);
                LayoutForCount(total);
                m_Pages = CurrentPages(total);
                for (var i = 0; i < m_OrderedIds.Count; i++)
                {
                    var li = allById[m_OrderedIds[i]];
                    li.IsFolderPickerItem = true;
                    li.IsInCurrentFolder = openFolder.ItemIds.Contains(li.ItemId);
                    Tile(i, total, li, allById);
                }
            }
            else if (openFolder != null)
            {
                for (var i = 0; i < openFolder.ItemIds.Count; i++)
                {
                    var id = openFolder.ItemIds[i];
                    if (allById.ContainsKey(id) && !m_OrderedIds.Contains(id))
                        m_OrderedIds.Add(id);
                }
                var total = m_OrderedIds.Count + 1;
                LayoutForCount(total);
                m_Pages = CurrentPages(total);
                for (var i = 0; i < m_OrderedIds.Count; i++)
                    Tile(i, total, allById[m_OrderedIds[i]], allById);
                Tile(m_OrderedIds.Count, total, new LibraryItem
                {
                    ItemId = FolderAddItemId,
                    Title = "Aggiungi",
                    Tagline = $"Aggiungi o rimuovi app in {openFolder.Name}",
                    Icon = "add",
                    Tint = new Color(0.24f, 0.30f, 0.44f, 0.94f),
                    IsFolderAddButton = true,
                }, allById);
            }
            else
            {
                var rootById = new Dictionary<string, LibraryItem>();
                var rootDefaultIds = new List<string>();
                var hiddenInFolders = new HashSet<string>(StringComparer.Ordinal);
                var folders = SpatialFolderStore.GetFolders(SpatialFolderScope.Apps);

                for (var f = 0; f < folders.Count; f++)
                {
                    var folder = folders[f];
                    rootDefaultIds.Add(folder.Id);
                    rootById[folder.Id] = new LibraryItem
                    {
                        ItemId = folder.Id,
                        Folder = folder,
                        Title = folder.Name,
                        Tagline = $"Apri cartella {folder.Name}",
                        Tint = new Color(0.24f, 0.28f, 0.38f, 0.72f),
                    };
                    for (var j = 0; j < folder.ItemIds.Count; j++)
                        hiddenInFolders.Add(folder.ItemIds[j]);
                }

                for (var i = 0; i < defaultAppIds.Count; i++)
                {
                    var id = defaultAppIds[i];
                    if (hiddenInFolders.Contains(id))
                        continue;
                    rootDefaultIds.Add(id);
                    rootById[id] = allById[id];
                }

                m_OrderedIds.AddRange(ApplySavedOrder(rootDefaultIds, PlayerPrefs.GetString(k_OrderPrefsKey, "")));
                var apps = m_OrderedIds.Count + 1;
                LayoutForCount(apps);
                m_Pages = CurrentPages(apps);

                for (var i = 0; i < m_OrderedIds.Count; i++)
                    Tile(i, apps, rootById[m_OrderedIds[i]], allById);

                Tile(m_OrderedIds.Count, apps, new LibraryItem
                {
                    ItemId = AddPhoneAppId,
                    Title = "Aggiungi",
                    Tagline = "Aggiungi app del telefono alla Home",
                    Icon = "add",
                    Tint = new Color(0.24f, 0.30f, 0.44f, 0.94f),
                }, allById);
            }

            RebuildPaging(Mathf.Max(1, m_Cells.Count));
            if (m_Root != null && !m_Root.TryGetComponent<AppLibraryScrollTarget>(out _))
                m_Root.gameObject.AddComponent<AppLibraryScrollTarget>().Initialize(this);
            UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
            RefreshReorderUi();
            MarkRunning();
            ShowPage(preservePage ? Mathf.Clamp(prevPage, 0, m_Pages - 1) : 0);
            RefreshAppHeader();
            if (transition != GridTransitionKind.None && m_Grid != null && !m_EnvironmentsShown && !m_PhonePickerShown)
                StartIncomingAnimation(m_Grid, CollectActiveCellsForApps(), transition, prevPanelSize, m_Root.sizeDelta, originPos);
        }

        public bool RemoveAppFromHome(string itemId)
        {
            if (IsAppFolderOpen && !m_AppFolderPickerMode)
            {
                m_SuppressFolderChangeRebuild = true;
                var removedFromFolder = SpatialFolderStore.RemoveItemFromFolder(SpatialFolderScope.Apps, m_OpenAppFolderId, itemId);
                m_SuppressFolderChangeRebuild = false;
                if (!removedFromFolder)
                    return false;
                RebuildLibrary(preservePage: true);
                return true;
            }
            if (SpatialFolderStore.IsFolderId(itemId))
                return DeleteAppFolder(itemId);
            if (!CanRemoveApp(itemId))
                return false;
            if (itemId.StartsWith(PhoneAppPrefix, StringComparison.Ordinal))
            {
                var pkg = itemId.Substring(PhoneAppPrefix.Length);
                if (!PhoneAppShortcutStore.RemoveStar(pkg))
                    return false;
            }
            else if (IsSystemApp(itemId))
            {
                SetSystemAppHidden(itemId, true);
            }
            else
            {
                return false;
            }
            m_SuppressFolderChangeRebuild = true;
            SpatialFolderStore.RemoveItemFromAllFolders(SpatialFolderScope.Apps, itemId);
            m_SuppressFolderChangeRebuild = false;
            m_OrderedIds.Remove(itemId);
            SaveOrder();
            RebuildLibrary(preservePage: true);
            return true;
        }

        void MoveItemAt(int fromIndex, int delta)
        {
            if (fromIndex < 0 || fromIndex >= m_OrderedIds.Count)
                return;
            var targetIndex = fromIndex + delta;
            if (IsAppFolderOpen && !m_AppFolderPickerMode)
            {
                m_SuppressFolderChangeRebuild = true;
                var moved = SpatialFolderStore.MoveItemInFolder(SpatialFolderScope.Apps, m_OpenAppFolderId, fromIndex, delta);
                m_SuppressFolderChangeRebuild = false;
                if (!moved)
                    return;
                m_ReorderSelectedId = null;
                RebuildLibrary(preservePage: true);
                ShowPage(CurrentPageOf(targetIndex));
                return;
            }
            if (!MoveItem(m_OrderedIds, fromIndex, delta))
                return;
            m_ReorderSelectedId = null;
            SaveOrder();
            RebuildLibrary(preservePage: true);
            ShowPage(CurrentPageOf(targetIndex));
        }

        void HandleReorderTileClick(string itemId)
        {
            if (!CanReorderApp(itemId))
                return;
            BeginGrab(itemId, isEnvironment: false);
        }

        void SaveOrder()
        {
            PlayerPrefs.SetString(k_OrderPrefsKey, string.Join(",", m_OrderedIds));
            PlayerPrefs.Save();
        }

        void RefreshReorderUi()
        {
            var editing = m_ReorderMode || (IsAppFolderOpen && m_AppFolderManageMode && !m_AppFolderPickerMode);
            for (var i = 0; i < m_Tiles.Count; i++)
            {
                var tile = m_Tiles[i];
                var reorderable = CanReorderApp(tile.Item.ItemId) && !tile.Item.IsFolderPickerItem;
                if (!editing && tile.Cell != null)
                {
                    tile.Cell.localRotation = Quaternion.identity;
                    tile.Cell.localScale = Vector3.one;
                    tile.Cell.anchoredPosition = tile.SlotPos;
                }
                if (tile.SelectionRing != null)
                    tile.SelectionRing.enabled = editing && reorderable &&
                                                 m_IsGrabbing && !m_GrabIsEnvironment &&
                                                 tile.Item.ItemId == m_GrabbedItemId;
            }
            SyncTrashBar();
        }

        void RebuildPaging(int apps)
        {
            if (m_Previous != null)
            {
                DestroySafe(m_Previous.gameObject);
                m_Previous = null;
            }
            if (m_Next != null)
            {
                DestroySafe(m_Next.gameObject);
                m_Next = null;
            }
            for (var i = 0; i < m_Dots.Count; i++)
            {
                if (m_Dots[i] != null)
                    DestroySafe(m_Dots[i].gameObject);
            }
            m_Dots.Clear();
            if (m_Pages <= 1)
                return;

            var size = CurrentPanelSize(apps);
            if (m_PortraitMode && !UseHoneycombApps)
            {
                // Compact bottom pager row inside the vertical smartphone frame (<  • •  >).
                var pagerY = -size.y / 2f + k_Padding + k_TaglineHeight + k_PalmPagerRowHeight * 0.5f;
                var arrowX = size.x / 2f - k_Padding - 25f;
                m_Previous = M3.IconButton("Previous Apps", m_Grid, "chevron_left", M3Button.Variant.Tonal,
                    new Vector2(-arrowX, pagerY), () => Turn(-1), 46f);
                m_Next = M3.IconButton("Next Apps", m_Grid, "chevron_right", M3Button.Variant.Tonal,
                    new Vector2(arrowX, pagerY), () => Turn(1), 46f);
                for (var page = 0; page < m_Pages; page++)
                {
                    var dotX = (page - (m_Pages - 1) / 2f) * k_DotSpacing;
                    m_Dots.Add(M3.Surface($"Page {page + 1}", m_Grid, new Vector2(dotX, pagerY), Vector2.one * k_DotSize, M3Theme.Outline,
                        M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Pure));
                }
            }
            else
            {
                var rowCount = UseHoneycombApps
                    ? Mathf.Max(1, EnvironmentRowCounts(k_HoneycombPerPage).Length)
                    : m_Rows;
                var gridHeight = rowCount * k_CellHeight + (rowCount - 1) * k_Gap;
                var y = size.y / 2f - k_Padding - gridHeight / 2f;
                var x = size.x / 2f - k_Padding - k_ArrowSize / 2f;
                m_Previous = M3.IconButton("Previous Apps", m_Grid, "chevron_left", M3Button.Variant.Tonal, new Vector2(-x, y), () => Turn(-1));
                m_Next = M3.IconButton("Next Apps", m_Grid, "chevron_right", M3Button.Variant.Tonal, new Vector2(x, y), () => Turn(1));
                var dotsY = -size.y / 2f + k_Padding + k_TaglineHeight + k_DotsHeight / 2f;
                for (var page = 0; page < m_Pages; page++)
                {
                    var dotX = (page - (m_Pages - 1) / 2f) * k_DotSpacing;
                    m_Dots.Add(M3.Surface($"Page {page + 1}", m_Grid, new Vector2(dotX, dotsY), Vector2.one * k_DotSize, M3Theme.Outline,
                        M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Pure));
                }
            }
            UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
        }

        // An arrow: the page before or after, stopping at the first and last.
        internal void Turn(int step)
        {
            var page = Mathf.Clamp(m_Page + step, 0, m_Pages - 1);
            if (page == m_Page)
                return;
            var prevSize = m_Root != null ? m_Root.sizeDelta : Vector2.zero;
            ShowPage(page);
            if (m_Grid != null && IsShown)
                StartIncomingAnimation(m_Grid, CollectActiveCellsForApps(), GridTransitionKind.PageTurn, prevSize, m_Root != null ? m_Root.sizeDelta : prevSize);
            Debug.Log($"[Demos] App library page {m_Page + 1} of {m_Pages}");
        }

        // Shows that page's tiles only, marks its dot, and dims an arrow that has no page to go to.
        void ShowPage(int page)
        {
            m_Page = Mathf.Clamp(page, 0, m_Pages - 1);
            var perPage = CurrentPerPage();
            for (var i = 0; i < m_Cells.Count; i++)
                m_Cells[i].SetActive(i / perPage == m_Page);
            for (var i = 0; i < m_Dots.Count; i++)
            {
                var active = i == m_Page;
                m_Dots[i].color = active ? M3Theme.Primary : M3Theme.Outline;
                m_Dots[i].rectTransform.sizeDelta = new Vector2(active ? k_ActiveDotWidth : k_DotSize, k_DotSize);
            }
            if (m_Previous != null)
                m_Previous.Interactable = m_Page > 0;
            if (m_Next != null)
                m_Next.Interactable = m_Page < m_Pages - 1;
            UpdateTaglineVisual();
        }

        // One app (or frosted 2x2 folder medallion): floating directly in space over its shadowed
        // white label, with optional reorder arrows while Reorder / Manage Mode is active.
        void Tile(int index, int apps, LibraryItem item, IReadOnlyDictionary<string, LibraryItem> catalogById = null)
        {
            var objectName = item.IsFolder ? $"Folder {item.Title}" : $"App {item.Title}";
            var slotPos = CurrentCellPosition(index, apps);
            var cell = M3.Group(objectName, m_Grid, slotPos,
                new Vector2(k_CellWidth, k_CellHeight));
            m_Cells.Add(cell.gameObject);

            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

            var selectionRing = M3.Surface("Selection Ring", cell, new Vector2(0f, 16f), new Vector2(88f, 88f),
                M3Theme.Primary, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.OutlineRing,
                rimStrength: 2.5f, sheenStrength: 0f);
            selectionRing.enabled = false;

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 16f), new Vector2(92f, 92f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            var capturedItem = item;
            button.onClick.AddListener(() => PickItem(capturedItem));
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

            if (item.IsFolder)
            {
                RenderAppFolderIcon(cell, item.Folder, catalogById);
            }
            else if (item.CustomIcon != null)
            {
                M3.Surface("Icon Backing", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                    M3Theme.SurfaceContainerHigh, M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Glossy,
                    rimStrength: 0.72f, sheenStrength: 0.85f);
                var rawImg = M3.RoundedScreen("App Icon", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                    M3Theme.k_ShapeFull, raycastTarget: false, rimStrength: 0.82f, sheenStrength: 0.45f);
                rawImg.texture = item.CustomIcon;
            }
            else
            {
                var tile = M3.Surface("Icon Tile", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                    item.Tint, M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Glossy, rimStrength: 0.95f, sheenStrength: 1.0f);
                M3.Icon("Icon", tile.rectTransform, item.Icon, 38f, Vector2.zero, Color.white);
            }

            GameObject folderAddedBadge = null;
            if (item.IsFolderPickerItem)
            {
                var checkBadge = M3.Surface("Added Badge", cell, new Vector2(28f, 44f), new Vector2(24f, 24f),
                    new Color(0.18f, 0.72f, 0.40f, 0.98f), M3Theme.k_ShapeFull, raycastTarget: false,
                    style: VisionSurfaceStyle.Glossy);
                M3.Icon("Check", checkBadge.rectTransform, "check", 15f, Vector2.zero, Color.white);
                checkBadge.gameObject.SetActive(item.IsInCurrentFolder);
                folderAddedBadge = checkBadge.gameObject;
            }

            var name = M3.TextWithShadow("Name", cell, item.Title, M3Theme.Type.LabelLarge, new Vector2(0f, -38f),
                new Vector2(k_CellWidth - 8f, 22f), Color.white);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            var running = M3.Surface("Running", cell, new Vector2(0f, -54f), new Vector2(14f, 4f), M3Theme.Primary,
                M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Pure).gameObject;
            running.SetActive(false);

            m_Tiles.Add(new TileRecord
            {
                Item = item,
                Cell = cell,
                SlotPos = slotPos,
                Running = running,
                SelectionRing = selectionRing,
                FolderAddedBadge = folderAddedBadge,
                Index = index,
            });
        }

        static readonly Vector2[] k_MiniPreviewOffsets =
        {
            new(-14f, 14f),
            new(14f, 14f),
            new(-14f, -14f),
            new(14f, -14f),
        };

        void RenderAppFolderIcon(RectTransform cell, SpatialFolder folder, IReadOnlyDictionary<string, LibraryItem> catalogById)
        {
            var backing = M3.Surface("Folder Backing", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                new Color(0.24f, 0.28f, 0.38f, 0.72f), M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Frosted, rimStrength: 1.15f, sheenStrength: 1.0f);
            var preview = M3.Group("FolderPreview", backing.rectTransform, Vector2.zero, new Vector2(60f, 60f));

            var shown = 0;
            if (folder != null && catalogById != null)
            {
                for (var i = 0; i < folder.ItemIds.Count && shown < 4; i++)
                {
                    if (!catalogById.TryGetValue(folder.ItemIds[i], out var member))
                        continue;
                    var offset = k_MiniPreviewOffsets[shown];
                    if (member.CustomIcon != null)
                    {
                        var miniScreen = M3.RoundedScreen($"Mini {shown}", preview, offset, new Vector2(24f, 24f),
                            M3Theme.k_ShapeFull, raycastTarget: false, rimStrength: 0.7f, sheenStrength: 0.3f);
                        miniScreen.texture = member.CustomIcon;
                    }
                    else
                    {
                        var miniCircle = M3.Surface($"Mini {shown}", preview, offset, new Vector2(24f, 24f),
                            member.Tint, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                            rimStrength: 0.7f, sheenStrength: 0.8f);
                        M3.Icon("MiniIcon", miniCircle.rectTransform, member.Icon, 13f, Vector2.zero, Color.white);
                    }
                    shown++;
                }
            }

            if (shown == 0)
                CreateProceduralSpriteIcon("EmptyFolderIcon", preview, M3Shapes.Folder, 34f, new Color(1f, 1f, 1f, 0.85f));
        }

        static Image CreateProceduralSpriteIcon(string name, RectTransform parent, Sprite sprite, float size, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(size, size);
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            img.preserveAspect = true;
            return img;
        }

        Vector2? FindTilePosition(string itemId)
        {
            if (string.IsNullOrEmpty(itemId))
                return null;
            for (var i = 0; i < m_Tiles.Count && i < m_Cells.Count; i++)
            {
                if (m_Tiles[i].Item.ItemId == itemId && m_Cells[i] != null)
                    return ((RectTransform)m_Cells[i].transform).anchoredPosition;
            }
            return null;
        }

        void PositionAppHeader(Vector2 panelSize)
        {
            if (m_AppHeader == null)
                return;
            m_AppHeader.anchoredPosition = new Vector2(0f, panelSize.y * 0.5f + k_AppHeaderHeight * 0.5f + 4f);
            m_AppHeader.sizeDelta = new Vector2(Mathf.Max(panelSize.x - 16f, 420f), k_AppHeaderHeight);
        }

        void HideAppHeader()
        {
            if (m_AppHeader != null)
                m_AppHeader.gameObject.SetActive(false);
        }

        void RefreshAppHeader()
        {
            if (m_Root == null || m_EnvironmentsShown || m_PhonePickerShown)
            {
                HideAppHeader();
                return;
            }
            if (m_PortraitMode && !IsAppFolderOpen)
            {
                HideAppHeader();
                return;
            }

            if (m_AppHeader != null)
            {
                DestroySafe(m_AppHeader.gameObject);
                m_AppHeader = null;
            }

            var panelSize = m_Root.sizeDelta;
            m_AppHeader = M3.Group("App Header", m_Root,
                new Vector2(0f, panelSize.y * 0.5f + k_AppHeaderHeight * 0.5f + 4f),
                new Vector2(Mathf.Max(panelSize.x - 16f, 420f), k_AppHeaderHeight));

            if (IsAppFolderOpen)
            {
                var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, m_OpenAppFolderId);
                if (folder == null)
                {
                    HideAppHeader();
                    return;
                }

                if (m_AppFolderPickerMode)
                {
                    var doneW = Mathf.Max(118f, M3.ButtonWidth("Fine", "check") + 8f);
                    var doneX = m_AppHeader.sizeDelta.x * 0.5f - doneW * 0.5f - 4f;
                    M3.Button("Folder Picker Done", m_AppHeader, "Fine", M3Button.Variant.Filled,
                        new Vector2(doneX, 0f), CloseAppFolderPicker, "check", width: doneW).Selected = true;

                    var titleW = Mathf.Clamp(m_AppHeader.sizeDelta.x - doneW - 24f, 220f, 340f);
                    var titlePill = M3.Surface("Folder Picker Title", m_AppHeader, new Vector2(-doneW * 0.5f - 6f, 0f),
                        new Vector2(titleW, 38f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull,
                        style: VisionSurfaceStyle.Frosted);
                    var titleTxt = M3.Text("Text", titlePill.rectTransform, $"Aggiungi a {folder.Name}",
                        M3Theme.Type.TitleMedium, Vector2.zero, new Vector2(titleW - 20f, 30f), M3Theme.OnSurface);
                    titleTxt.textWrappingMode = TextWrappingModes.NoWrap;
                }
                else
                {
                    var backW = Mathf.Max(124f, M3.ButtonWidth("Indietro", "chevron_left") + 8f);
                    var backX = -m_AppHeader.sizeDelta.x * 0.5f + backW * 0.5f + 4f;
                    M3.Button("Folder Back", m_AppHeader, "Indietro", M3Button.Variant.Tonal,
                        new Vector2(backX, 0f), CloseAppFolder, "chevron_left", width: backW);

                    var editLabel = m_AppFolderManageMode ? "Fine" : "Gestisci";
                    var editIcon = m_AppFolderManageMode ? "check" : "edit";
                    var editW = Mathf.Max(126f, M3.ButtonWidth(editLabel, editIcon) + 8f);
                    var editX = m_AppHeader.sizeDelta.x * 0.5f - editW * 0.5f - 4f;
                    var editBtn = M3.Button("Folder Manage", m_AppHeader, editLabel,
                        m_AppFolderManageMode ? M3Button.Variant.Filled : M3Button.Variant.Tonal,
                        new Vector2(editX, 0f), () =>
                        {
                            m_AppFolderManageMode = !m_AppFolderManageMode;
                            if (!m_AppFolderManageMode)
                                ClearGrab();
                            SyncTrashBar();
                            RebuildLibrary(preservePage: true);
                        }, editIcon, width: editW);
                    editBtn.Selected = m_AppFolderManageMode;

                    var rightUsed = editW + 8f;
                    if (m_AppFolderManageMode)
                    {
                        var delX = editX - editW * 0.5f - 28f;
                        M3.IconButton("Folder Delete", m_AppHeader, "delete", M3Button.Variant.Tonal,
                            new Vector2(delX, 0f), () => DeleteAppFolder(folder.Id), 40f);
                        rightUsed += 50f;
                    }

                    var titleW = Mathf.Clamp(m_AppHeader.sizeDelta.x - backW - rightUsed - 24f, 140f, 240f);
                    var titleX = (backX + backW * 0.5f + (m_AppHeader.sizeDelta.x * 0.5f - rightUsed)) * 0.5f;
                    BuildTappableFolderTitlePill(m_AppHeader, new Vector2(titleX, 0f), titleW, folder.Name,
                        () => OpenFolderRenameKeyboard(SpatialFolderScope.Apps, folder.Id));
                }
            }
            else
            {
                const float gap = 12f;
                var newFolderW = Mathf.Max(154f, M3.ButtonWidth("Cartella", "add") + 8f);
                var manageLabel = m_ReorderMode ? "Fine" : "Gestisci";
                var manageIcon = m_ReorderMode ? "check" : "edit";
                var manageW = Mathf.Max(136f, M3.ButtonWidth(manageLabel, manageIcon) + 8f);
                var totalW = newFolderW + gap + manageW;
                var newX = -totalW * 0.5f + newFolderW * 0.5f;
                var manageX = totalW * 0.5f - manageW * 0.5f;

                M3.Button("New App Folder", m_AppHeader, "Cartella", M3Button.Variant.Tonal,
                    new Vector2(newX, 0f), () => CreateAppFolder(openPicker: true), "add", width: newFolderW);

                var manageBtn = M3.Button("Manage Apps", m_AppHeader, manageLabel,
                    m_ReorderMode ? M3Button.Variant.Filled : M3Button.Variant.Tonal,
                    new Vector2(manageX, 0f), ToggleReorderMode, manageIcon, width: manageW);
                manageBtn.Selected = m_ReorderMode;
            }

            UiRenderQueue.ApplyRecursive(m_AppHeader, UiRenderQueue.k_PalmOverlayQueue);
        }

        static void BuildTappableFolderTitlePill(RectTransform header, Vector2 pos, float width, string title, Action onClick)
        {
            var pill = M3.Surface("Folder Title Pill", header, pos, new Vector2(width, 38f),
                M3Theme.SurfaceContainer, M3Theme.k_ShapeFull, raycastTarget: true, style: VisionSurfaceStyle.Frosted);
            var btn = pill.gameObject.AddComponent<Button>();
            btn.transition = Selectable.Transition.None;
            btn.targetGraphic = pill;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var state = M3.Surface("Title State", pill.rectTransform, Vector2.zero, new Vector2(width, 38f),
                Color.clear, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            pill.gameObject.AddComponent<M3StateLayer>().Initialize(state, btn, Color.white);

            var txt = M3.Text("Folder Title", pill.rectTransform, title, M3Theme.Type.TitleMedium,
                new Vector2(-10f, 0f), new Vector2(width - 44f, 30f), M3Theme.OnSurface);
            txt.textWrappingMode = TextWrappingModes.NoWrap;
            txt.overflowMode = TextOverflowModes.Ellipsis;
            M3.Icon("Rename Icon", pill.rectTransform, "edit", 16f, new Vector2(width * 0.5f - 18f, 0f),
                M3Theme.OnSurfaceVariant);
        }

        enum RootEnvSlotKind { Folder, Env, ArRoom, AddMore }
        struct RootEnvSlot
        {
            public RootEnvSlotKind Kind;
            public SpatialFolder Folder;
            public int EnvIndex;
            public SavedEnvironment Env;
        }

        int CurrentEnvPage
        {
            get
            {
                return m_EnvMode switch
                {
                    EnvPickerMode.MyEnvironments => m_EnvMyPage,
                    EnvPickerMode.FolderView or EnvPickerMode.FolderPicker => m_EnvFolderPage,
                    _ => m_EnvBrowsePage,
                };
            }
        }
        internal bool CanScrollEnvironments => m_EnvironmentsShown && m_EnvTotalPages > 1;

        public SpatialFolder CreateEnvFolder(string name = null, IEnumerable<string> initialItems = null, bool openPicker = true)
        {
            m_SuppressFolderChangeRebuild = true;
            var folder = SpatialFolderStore.CreateFolder(SpatialFolderScope.Environments, name, initialItems);
            m_SuppressFolderChangeRebuild = false;
            if (folder == null)
                return null;

            if (openPicker)
            {
                m_OpenEnvFolderId = folder.Id;
                m_EnvFolderManageMode = false;
                m_EnvManageMode = false;
                m_EnvFolderPage = 0;
                m_EnvMode = EnvPickerMode.FolderPicker;
                m_FolderOpenedAt = Time.unscaledTime;
                m_NextEnvTransition = GridTransitionKind.FolderOpen;
                m_PendingEnvOrigin = Vector2.zero;
                if (m_EnvironmentsShown)
                    RebuildEnvironmentsGrid();
            }
            else if (m_EnvironmentsShown)
            {
                RebuildEnvironmentsGrid();
            }
            return folder;
        }

        public void OpenEnvFolder(string folderId, Vector2? originPos = null)
        {
            var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, folderId);
            if (folder == null)
                return;
            ClearGrab();
            m_OpenEnvFolderId = folder.Id;
            m_EnvManageMode = false;
            m_EnvFolderManageMode = false;
            m_EnvFolderPage = 0;
            m_EnvMode = EnvPickerMode.FolderView;
            m_FolderOpenedAt = Time.unscaledTime;
            m_FolderRenameKeyboard?.Hide();
            m_NextEnvTransition = GridTransitionKind.FolderOpen;
            m_PendingEnvOrigin = originPos ?? FindEnvBubblePosition($"EnvironmentFolder {folder.Name}");
            SyncTrashBar();
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
        }

        public void CloseEnvFolder()
        {
            if (string.IsNullOrEmpty(m_OpenEnvFolderId))
                return;
            ClearGrab();
            m_OpenEnvFolderId = null;
            m_EnvFolderManageMode = false;
            m_EnvMode = EnvPickerMode.MyEnvironments;
            m_FolderRenameKeyboard?.Hide();
            m_NextEnvTransition = GridTransitionKind.FolderClose;
            SyncTrashBar();
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
        }

        public void OpenEnvFolderPicker(string folderId)
        {
            var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, folderId);
            if (folder == null)
                return;
            m_OpenEnvFolderId = folder.Id;
            m_EnvFolderManageMode = false;
            m_EnvFolderPage = 0;
            m_EnvMode = EnvPickerMode.FolderPicker;
            m_FolderOpenedAt = Time.unscaledTime;
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
        }

        public void CloseEnvFolderPicker()
        {
            if (m_EnvMode != EnvPickerMode.FolderPicker)
                return;
            m_EnvMode = string.IsNullOrEmpty(m_OpenEnvFolderId)
                ? EnvPickerMode.MyEnvironments
                : EnvPickerMode.FolderView;
            m_EnvFolderPage = 0;
            m_FolderOpenedAt = Time.unscaledTime;
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
        }

        public bool DeleteEnvFolder(string folderId)
        {
            m_SuppressFolderChangeRebuild = true;
            var deleted = SpatialFolderStore.DeleteFolder(SpatialFolderScope.Environments, folderId);
            m_SuppressFolderChangeRebuild = false;
            if (!deleted)
                return false;
            if (string.Equals(m_OpenEnvFolderId, folderId, StringComparison.Ordinal))
            {
                m_OpenEnvFolderId = null;
                m_EnvFolderManageMode = false;
                m_EnvMode = EnvPickerMode.MyEnvironments;
                m_NextEnvTransition = GridTransitionKind.FolderClose;
            }
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
            return true;
        }

        internal void TurnEnvironments(int step)
        {
            if (m_EnvTotalPages <= 1)
                return;
            if (m_EnvMode == EnvPickerMode.MyEnvironments)
            {
                var next = Mathf.Clamp(m_EnvMyPage + step, 0, m_EnvTotalPages - 1);
                if (next == m_EnvMyPage)
                    return;
                m_EnvMyPage = next;
            }
            else if (m_EnvMode == EnvPickerMode.FolderView || m_EnvMode == EnvPickerMode.FolderPicker)
            {
                var next = Mathf.Clamp(m_EnvFolderPage + step, 0, m_EnvTotalPages - 1);
                if (next == m_EnvFolderPage)
                    return;
                m_EnvFolderPage = next;
            }
            else if (m_EnvMode == EnvPickerMode.PolyHavenBrowse || m_EnvMode == EnvPickerMode.BuiltInRestore)
            {
                var next = Mathf.Clamp(m_EnvBrowsePage + step, 0, m_EnvTotalPages - 1);
                if (next == m_EnvBrowsePage)
                    return;
                m_EnvBrowsePage = next;
            }
            m_NextEnvTransition = GridTransitionKind.PageTurn;
            RebuildEnvironmentsGrid();
        }

        Vector2 CurrentEnvironmentPanelSize()
        {
            var (bubbleCount, paged) = GetCurrentEnvironmentPageBubbleCount();
            var gridSize = EnvironmentGridSize(Mathf.Max(1, bubbleCount));
            var arrowsWidth = paged ? 2f * (k_ArrowSize + k_Gap) : 0f;
            var width = Mathf.Max(k_EnvMinPanelWidth, gridSize.x + arrowsWidth);
            var height = gridSize.y + k_EnvHeaderHeight + k_EnvFooterHeight;
            return new Vector2(width, height);
        }

        int GetOpenEnvFolderTotalBubbles(SpatialFolder folder, bool picker)
        {
            if (picker)
                return Mathf.Max(1, EnvironmentLibraryStore.Count);
            if (folder == null)
                return 1;
            var count = 0;
            for (var i = 0; i < folder.ItemIds.Count; i++)
            {
                if (EnvironmentLibraryStore.Contains(folder.ItemIds[i]))
                    count++;
            }
            return count + 1;
        }

        (int count, bool paged) GetCurrentEnvironmentPageBubbleCount()
        {
            switch (m_EnvMode)
            {
                case EnvPickerMode.CinemaColors:
                    return (EnvironmentManager.CinemaColorCount, false);
                case EnvPickerMode.PolyHavenCategories:
                    return (PolyHavenClient.Categories.Count + 1, false);
                case EnvPickerMode.BuiltInRestore:
                {
                    var total = EnvironmentLibraryStore.BuiltInCatalog.Count;
                    var pages = HoneycombPages(Mathf.Max(1, total));
                    var page = Mathf.Clamp(m_EnvBrowsePage, 0, pages - 1);
                    var onPage = Mathf.Min(k_HoneycombPerPage, Mathf.Max(1, total - page * k_HoneycombPerPage));
                    return (onPage, pages > 1);
                }
                case EnvPickerMode.FolderView:
                case EnvPickerMode.FolderPicker:
                {
                    var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId);
                    var total = GetOpenEnvFolderTotalBubbles(folder, m_EnvMode == EnvPickerMode.FolderPicker);
                    var pages = HoneycombPages(total);
                    var page = Mathf.Clamp(m_EnvFolderPage, 0, pages - 1);
                    var onPage = Mathf.Min(k_HoneycombPerPage, Mathf.Max(1, total - page * k_HoneycombPerPage));
                    return (onPage, pages > 1);
                }
                case EnvPickerMode.PolyHavenBrowse:
                {
                    var items = GetBrowseResults();
                    var total = items.Count;
                    var pages = Mathf.Max(1, (total + k_EnvBrowsePerPage - 1) / k_EnvBrowsePerPage);
                    var page = Mathf.Clamp(m_EnvBrowsePage, 0, pages - 1);
                    var onPage = total == 0 ? 0 : Mathf.Min(k_EnvBrowsePerPage, total - page * k_EnvBrowsePerPage);
                    return (onPage, pages > 1);
                }
                default:
                {
                    var total = TotalEnvironmentBubbleCount;
                    if (total <= 15)
                        return (total, false);
                    var pages = Mathf.Max(1, (total + k_EnvBrowsePerPage - 1) / k_EnvBrowsePerPage);
                    var page = Mathf.Clamp(m_EnvMyPage, 0, pages - 1);
                    var onPage = Mathf.Min(k_EnvBrowsePerPage, total - page * k_EnvBrowsePerPage);
                    return (onPage, pages > 1);
                }
            }
        }

        List<PolyHavenAssetEntry> GetBrowseResults()
        {
            if (m_PolyHavenCatalog == null || m_PolyHavenCatalog.Count == 0)
                return new List<PolyHavenAssetEntry>();
            if (!string.IsNullOrWhiteSpace(m_EnvSearchQuery))
                return PolyHavenClient.SearchCatalog(m_PolyHavenCatalog, m_EnvSearchQuery, m_SelectedCategoryApiName);
            return PolyHavenClient.FilterByCategory(m_PolyHavenCatalog, m_SelectedCategoryApiName);
        }

        void BuildEnvironmentsGrid()
        {
            if (m_EnvironmentsBuilt)
                return;
            RebuildEnvironmentsGrid();
        }

        void RegisterEnvThumb(string assetId, RawImage img)
        {
            if (string.IsNullOrEmpty(assetId) || img == null)
                return;
            if (!m_EnvThumbImages.TryGetValue(assetId, out var list))
            {
                list = new List<RawImage>(2);
                m_EnvThumbImages[assetId] = list;
            }
            list.Add(img);
        }

        void RebuildEnvironmentsGrid()
        {
            if (m_Root == null)
                return;
            m_EnvironmentsBuilt = true;

            var prevPanelSize = m_Root.sizeDelta;
            var transition = m_NextEnvTransition;
            m_NextEnvTransition = GridTransitionKind.None;
            var originPos = m_PendingEnvOrigin;
            m_PendingEnvOrigin = null;

            if (m_EnvironmentsGrid != null)
            {
                if (transition != GridTransitionKind.None && m_EnvironmentsShown && Application.isPlaying)
                    DetachOutgoingEphemeral(ref m_EnvironmentsGrid, transition);
                else
                {
                    DestroySafe(m_EnvironmentsGrid.gameObject);
                    m_EnvironmentsGrid = null;
                }
            }
            m_EnvPrevious = null;
            m_EnvNext = null;
            m_EnvBubbles.Clear();
            m_EnvThumbImages.Clear();
            m_EnvProgressLabels.Clear();
            m_EnvProgressBadges.Clear();
            m_EnvDownloadedBadges.Clear();

            if ((m_EnvMode == EnvPickerMode.FolderView || m_EnvMode == EnvPickerMode.FolderPicker) &&
                SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId) == null)
            {
                m_OpenEnvFolderId = null;
                m_EnvFolderManageMode = false;
                m_EnvMode = EnvPickerMode.MyEnvironments;
            }

            var (pageCountBubbles, _) = GetCurrentEnvironmentPageBubbleCount();
            var panelSize = CurrentEnvironmentPanelSize();
            m_Root.sizeDelta = panelSize;
            m_EnvironmentsGrid = M3.Group("Environments Grid", m_Root, Vector2.zero, panelSize);
            var gridCenterY = (k_EnvFooterHeight - k_EnvHeaderHeight) * 0.5f;

            BuildEnvironmentsHeader(panelSize);

            switch (m_EnvMode)
            {
                case EnvPickerMode.PolyHavenCategories:
                    m_EnvTotalPages = 1;
                    BuildCategoryBubbles(gridCenterY);
                    break;
                case EnvPickerMode.PolyHavenBrowse:
                    BuildPolyHavenBrowseBubbles(panelSize, gridCenterY);
                    break;
                case EnvPickerMode.CinemaColors:
                    m_EnvTotalPages = 1;
                    BuildCinemaColorBubbles(gridCenterY);
                    break;
                case EnvPickerMode.BuiltInRestore:
                    BuildBuiltInRestoreBubbles(panelSize, gridCenterY);
                    break;
                case EnvPickerMode.FolderView:
                    BuildEnvFolderBubbles(panelSize, gridCenterY);
                    break;
                case EnvPickerMode.FolderPicker:
                    BuildEnvFolderPickerBubbles(panelSize, gridCenterY);
                    break;
                default:
                    BuildMyEnvironmentBubbles(panelSize, gridCenterY, pageCountBubbles);
                    break;
            }

            BuildEnvironmentsFooter(panelSize);
            if (m_EnvironmentsShown)
            {
                UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
                RefreshEnvironmentSelection();
                if (transition != GridTransitionKind.None)
                    StartIncomingAnimation(m_EnvironmentsGrid, CollectChildCells(m_EnvironmentsGrid), transition, prevPanelSize, panelSize, originPos);
                m_Settings?.RefreshPlacement();
            }
        }

        void BuildEnvironmentsHeader(Vector2 panelSize)
        {
            var headerY = panelSize.y * 0.5f - k_EnvHeaderHeight * 0.5f - 4f;
            var header = M3.Group("Env Header", m_EnvironmentsGrid, new Vector2(0f, headerY),
                new Vector2(panelSize.x - 24f, k_EnvHeaderHeight));

            if (m_EnvMode == EnvPickerMode.MyEnvironments)
            {
                var manageLabel = m_EnvManageMode ? "Fine" : "Gestisci";
                var manageIcon = m_EnvManageMode ? "check" : "edit";
                var manageWidth = Mathf.Max(136f, M3.ButtonWidth(manageLabel, manageIcon) + 8f);
                var folderWidth = Mathf.Max(148f, M3.ButtonWidth("Cartella", "add") + 8f);
                const float titleWidth = 186f;
                const float gap = 10f;
                var totalW = titleWidth + gap + folderWidth + gap + manageWidth;
                var cursorX = -totalW * 0.5f;

                var titlePill = M3.Surface("Env Title Pill", header, new Vector2(cursorX + titleWidth * 0.5f, 0f),
                    new Vector2(titleWidth, 38f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Frosted);
                var titleText = M3.Text("Env Title", titlePill.rectTransform, "Ambienti 360°", M3Theme.Type.TitleMedium,
                    Vector2.zero, new Vector2(titleWidth - 20f, 30f), M3Theme.OnSurface);
                titleText.textWrappingMode = TextWrappingModes.NoWrap;
                cursorX += titleWidth + gap;

                M3.Button("Env New Folder", header, "Cartella", M3Button.Variant.Tonal,
                    new Vector2(cursorX + folderWidth * 0.5f, 0f), () => CreateEnvFolder(openPicker: true),
                    "add", width: folderWidth);
                cursorX += folderWidth + gap;

                var manageBtn = M3.Button("Env Manage", header, manageLabel,
                    m_EnvManageMode ? M3Button.Variant.Filled : M3Button.Variant.Tonal,
                    new Vector2(cursorX + manageWidth * 0.5f, 0f), ToggleEnvManageMode, manageIcon, width: manageWidth);
                if (manageBtn.Label != null)
                {
                    manageBtn.Label.textWrappingMode = TextWrappingModes.NoWrap;
                    manageBtn.Label.overflowMode = TextOverflowModes.Overflow;
                }
                manageBtn.Selected = m_EnvManageMode;
                return;
            }

            if (m_EnvMode == EnvPickerMode.FolderView)
            {
                var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId);
                var backW = Mathf.Max(124f, M3.ButtonWidth("Indietro", "chevron_left") + 8f);
                var backX = -header.sizeDelta.x * 0.5f + backW * 0.5f + 4f;
                M3.Button("Env Back", header, "Indietro", M3Button.Variant.Tonal, new Vector2(backX, 0f),
                    OnEnvBackClicked, "chevron_left", width: backW);

                var editLabel = m_EnvFolderManageMode ? "Fine" : "Gestisci";
                var editIcon = m_EnvFolderManageMode ? "check" : "edit";
                var editW = Mathf.Max(126f, M3.ButtonWidth(editLabel, editIcon) + 8f);
                var editX = header.sizeDelta.x * 0.5f - editW * 0.5f - 4f;
                var editBtn = M3.Button("Env Folder Manage", header, editLabel,
                    m_EnvFolderManageMode ? M3Button.Variant.Filled : M3Button.Variant.Tonal,
                    new Vector2(editX, 0f), () =>
                    {
                        m_EnvFolderManageMode = !m_EnvFolderManageMode;
                        if (!m_EnvFolderManageMode)
                            ClearGrab();
                        SyncTrashBar();
                        RebuildEnvironmentsGrid();
                    }, editIcon, width: editW);
                editBtn.Selected = m_EnvFolderManageMode;

                var rightUsed = editW + 8f;
                if (m_EnvFolderManageMode && folder != null)
                {
                    var delX = editX - editW * 0.5f - 28f;
                    M3.IconButton("Env Folder Delete", header, "delete", M3Button.Variant.Tonal,
                        new Vector2(delX, 0f), () => DeleteEnvFolder(folder.Id), 40f);
                    rightUsed += 50f;
                }

                var titleW = Mathf.Clamp(header.sizeDelta.x - backW - rightUsed - 24f, 140f, 240f);
                var titleX = (backX + backW * 0.5f + (header.sizeDelta.x * 0.5f - rightUsed)) * 0.5f;
                if (folder != null)
                {
                    BuildTappableFolderTitlePill(header, new Vector2(titleX, 0f), titleW, folder.Name,
                        () => OpenFolderRenameKeyboard(SpatialFolderScope.Environments, folder.Id));
                }
                return;
            }

            if (m_EnvMode == EnvPickerMode.FolderPicker)
            {
                var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId);
                var doneW = Mathf.Max(118f, M3.ButtonWidth("Fine", "check") + 8f);
                var doneX = header.sizeDelta.x * 0.5f - doneW * 0.5f - 4f;
                M3.Button("Env Folder Picker Done", header, "Fine", M3Button.Variant.Filled,
                    new Vector2(doneX, 0f), CloseEnvFolderPicker, "check", width: doneW).Selected = true;

                var titleW = Mathf.Clamp(header.sizeDelta.x - doneW - 24f, 220f, 340f);
                var titlePill = M3.Surface("Env Folder Picker Title", header, new Vector2(-doneW * 0.5f - 6f, 0f),
                    new Vector2(titleW, 38f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull,
                    style: VisionSurfaceStyle.Frosted);
                var titleText = M3.Text("Title", titlePill.rectTransform,
                    $"Aggiungi a {(folder != null ? folder.Name : "Cartella")}",
                    M3Theme.Type.TitleMedium, Vector2.zero, new Vector2(titleW - 20f, 30f), M3Theme.OnSurface);
                titleText.textWrappingMode = TextWrappingModes.NoWrap;
                return;
            }

            var backLabel = (m_EnvMode == EnvPickerMode.PolyHavenBrowse || m_EnvMode == EnvPickerMode.BuiltInRestore)
                ? "Categorie"
                : (m_EnvMode == EnvPickerMode.CinemaColors && !string.IsNullOrEmpty(m_OpenEnvFolderId) ? "Cartella" : "Ambienti");
            var backWidth = Mathf.Max(148f, M3.ButtonWidth(backLabel, "chevron_left") + 8f);
            var leftX = -header.sizeDelta.x * 0.5f + backWidth * 0.5f + 4f;
            var backBtn = M3.Button("Env Back", header, backLabel, M3Button.Variant.Tonal, new Vector2(leftX, 0f),
                OnEnvBackClicked, "chevron_left", width: backWidth);
            if (backBtn.Label != null)
            {
                backBtn.Label.textWrappingMode = TextWrappingModes.NoWrap;
                backBtn.Label.overflowMode = TextOverflowModes.Overflow;
            }

            if (m_EnvMode == EnvPickerMode.CinemaColors || m_EnvMode == EnvPickerMode.BuiltInRestore)
            {
                const float titleWidth = 232f;
                var heading = m_EnvMode == EnvPickerMode.BuiltInRestore ? "Ambienti predefiniti" : "Colore Sala Cinema";
                var titlePill = M3.Surface("Cinema Color Title Pill", header, new Vector2(0f, 0f),
                    new Vector2(titleWidth, 38f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull,
                    style: VisionSurfaceStyle.Frosted);
                var titleText = M3.Text("Cinema Color Title", titlePill.rectTransform, heading,
                    M3Theme.Type.TitleMedium, Vector2.zero, new Vector2(titleWidth - 20f, 30f), M3Theme.OnSurface);
                titleText.textWrappingMode = TextWrappingModes.NoWrap;
                return;
            }

            var searchWidth = Mathf.Clamp(header.sizeDelta.x - backWidth - 76f, 180f, 340f);
            var searchX = leftX + backWidth * 0.5f + 12f + searchWidth * 0.5f;
            var searchPill = M3.Surface("Search Pill", header, new Vector2(searchX, 0f),
                new Vector2(searchWidth, 42f), M3Theme.SurfaceContainerHigh, M3Theme.k_ShapeFull,
                raycastTarget: true, style: VisionSurfaceStyle.Frosted);
            var searchBtn = searchPill.gameObject.AddComponent<Button>();
            searchBtn.transition = Selectable.Transition.None;
            searchBtn.targetGraphic = searchPill;
            searchBtn.onClick.AddListener(OpenSearchKeyboard);
            var state = M3.Surface("Search State", searchPill.rectTransform, Vector2.zero,
                new Vector2(searchWidth, 42f), Color.clear, M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Pure);
            searchPill.gameObject.AddComponent<M3StateLayer>().Initialize(state, searchBtn, Color.white);

            M3.Icon("Search Icon", searchPill.rectTransform, "search", 20f,
                new Vector2(-searchWidth * 0.5f + 22f, 0f), M3Theme.OnSurfaceVariant);

            var hasQuery = !string.IsNullOrWhiteSpace(m_EnvSearchQuery);
            var placeholder = m_EnvMode == EnvPickerMode.PolyHavenBrowse && !string.IsNullOrEmpty(m_SelectedCategoryTitleIt)
                ? $"Cerca in {m_SelectedCategoryTitleIt}..."
                : "Cerca per nome...";
            var queryDisplay = hasQuery ? m_EnvSearchQuery : placeholder;
            var queryText = M3.Text("Search Text", searchPill.rectTransform, queryDisplay, M3Theme.Type.BodyMedium,
                new Vector2(8f, 0f), new Vector2(searchWidth - 62f, 34f),
                hasQuery ? M3Theme.OnSurface : M3Theme.OnSurfaceVariant, TextAlignmentOptions.Left);
            queryText.textWrappingMode = TextWrappingModes.NoWrap;

            if (hasQuery)
            {
                var clearX = searchX + searchWidth * 0.5f + 26f;
                M3.IconButton("Clear Search", header, "close", M3Button.Variant.Tonal,
                    new Vector2(clearX, 0f), ClearEnvSearch, 40f);
            }
        }

        void BuildEnvironmentsFooter(Vector2 panelSize)
        {
            var footerY = -panelSize.y * 0.5f + k_EnvFooterHeight * 0.5f + 4f;
            string footerText;
            if (m_EnvMode == EnvPickerMode.CinemaColors)
            {
                footerText = "Scegli il colore della Sala Cinema";
            }
            else if (m_EnvMode == EnvPickerMode.BuiltInRestore)
            {
                footerText = m_EnvTotalPages > 1
                    ? $"Pagina {m_EnvBrowsePage + 1} / {m_EnvTotalPages}  •  {m_EnvStatusMessage}"
                    : (string.IsNullOrEmpty(m_EnvStatusMessage)
                        ? "Tocca un ambiente predefinito per aggiungerlo o rimuoverlo"
                        : m_EnvStatusMessage);
            }
            else if (m_EnvMode == EnvPickerMode.FolderPicker)
            {
                footerText = m_EnvTotalPages > 1
                    ? $"Pagina {CurrentEnvPage + 1} / {m_EnvTotalPages}  •  Tocca gli ambienti da includere"
                    : "Tocca gli ambienti per aggiungerli o rimuoverli dalla cartella";
            }
            else if (m_EnvMode == EnvPickerMode.FolderView)
            {
                footerText = m_EnvFolderManageMode
                    ? (m_IsGrabbing ? k_GrabPrompt : k_ReorderPrompt)
                    : (m_EnvTotalPages > 1 ? $"Pagina {CurrentEnvPage + 1} / {m_EnvTotalPages}" : "Griglia 4-5-4 cartella ambienti");
            }
            else if (m_EnvMode == EnvPickerMode.MyEnvironments && m_EnvManageMode)
            {
                footerText = m_IsGrabbing ? k_GrabPrompt : k_ReorderPrompt;
            }
            else
            {
                var parts = new List<string>(3) { PolyHavenClient.AttributionText };
                if (m_EnvTotalPages > 1)
                    parts.Add($"Pagina {CurrentEnvPage + 1} / {m_EnvTotalPages}");
                if (!string.IsNullOrEmpty(m_EnvStatusMessage))
                    parts.Add(m_EnvStatusMessage);
                else if (m_EnvTotalPages <= 1 && m_EnvMode == EnvPickerMode.PolyHavenBrowse &&
                         !string.IsNullOrEmpty(m_SelectedCategoryTitleIt))
                    parts.Add(m_SelectedCategoryTitleIt);

                footerText = string.Join("  •  ", parts);
            }

            var pillWidth = Mathf.Clamp(panelSize.x - 40f, 260f, 520f);
            var pill = M3.Surface("PolyHaven Attribution Pill", m_EnvironmentsGrid, new Vector2(0f, footerY),
                new Vector2(pillWidth, 28f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull,
                style: VisionSurfaceStyle.Frosted);
            var txt = M3.Text("PolyHaven Attribution", pill.rectTransform, footerText, M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(pillWidth - 20f, 22f), M3Theme.OnSurfaceVariant);
            txt.textWrappingMode = TextWrappingModes.NoWrap;
        }

        void CollectRootEnvironmentSlots(List<RootEnvSlot> slots)
        {
            slots.Clear();
            m_EnvRootOrderedIds.Clear();
            var byId = new Dictionary<string, RootEnvSlot>(StringComparer.Ordinal);
            var defaultIds = new List<string>();

            var folders = SpatialFolderStore.GetFolders(SpatialFolderScope.Environments);
            for (var i = 0; i < folders.Count; i++)
            {
                var f = folders[i];
                if (string.IsNullOrEmpty(f.Id) || byId.ContainsKey(f.Id))
                    continue;
                defaultIds.Add(f.Id);
                byId[f.Id] = new RootEnvSlot { Kind = RootEnvSlotKind.Folder, Folder = f };
            }

            var entries = EnvironmentLibraryStore.Entries;
            for (var i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (SpatialFolderStore.IsItemInAnyFolder(SpatialFolderScope.Environments, e.Id) || byId.ContainsKey(e.Id))
                    continue;
                defaultIds.Add(e.Id);
                byId[e.Id] = new RootEnvSlot { Kind = RootEnvSlotKind.Env, EnvIndex = i, Env = e };
            }

            m_EnvRootOrderedIds.AddRange(ApplySavedOrder(defaultIds, PlayerPrefs.GetString(k_EnvOrderPrefsKey, "")));
            for (var i = 0; i < m_EnvRootOrderedIds.Count; i++)
                slots.Add(byId[m_EnvRootOrderedIds[i]]);

            slots.Add(new RootEnvSlot { Kind = RootEnvSlotKind.ArRoom });
            slots.Add(new RootEnvSlot { Kind = RootEnvSlotKind.AddMore });
        }

        void SaveEnvOrder()
        {
            PlayerPrefs.SetString(k_EnvOrderPrefsKey, string.Join(",", m_EnvRootOrderedIds));
            PlayerPrefs.Save();
            EnvironmentLibraryStore.ReorderByIds(m_EnvRootOrderedIds);
        }

        void BuildMyEnvironmentBubbles(Vector2 panelSize, float gridCenterY, int expectedPageCount)
        {
            var slots = new List<RootEnvSlot>();
            CollectRootEnvironmentSlots(slots);
            var total = slots.Count;
            if (total <= 15)
            {
                m_EnvTotalPages = 1;
                m_EnvMyPage = 0;
                BuildMyEnvironmentSlice(slots, 0, total, gridCenterY);
                return;
            }

            m_EnvTotalPages = Mathf.Max(1, (total + k_EnvBrowsePerPage - 1) / k_EnvBrowsePerPage);
            m_EnvMyPage = Mathf.Clamp(m_EnvMyPage, 0, m_EnvTotalPages - 1);
            var start = m_EnvMyPage * k_EnvBrowsePerPage;
            var countOnPage = Mathf.Min(k_EnvBrowsePerPage, total - start);
            BuildMyEnvironmentSlice(slots, start, countOnPage, gridCenterY);
            BuildEnvPagingArrows(panelSize, gridCenterY, m_EnvMyPage, m_EnvTotalPages);
        }

        void BuildMyEnvironmentSlice(List<RootEnvSlot> slots, int startSlot, int countOnPage, float gridCenterY)
        {
            for (var slot = 0; slot < countOnPage; slot++)
            {
                var item = slots[startSlot + slot];
                var pos = EnvironmentBubblePosition(slot, countOnPage) + new Vector2(0f, gridCenterY);
                switch (item.Kind)
                {
                    case RootEnvSlotKind.Folder:
                        BuildEnvFolderBubble(pos, item.Folder, startSlot + slot);
                        break;
                    case RootEnvSlotKind.Env:
                        BuildMyEnvBubble(pos, item.EnvIndex, item.Env, inFolderView: false, editableIndex: startSlot + slot);
                        break;
                    case RootEnvSlotKind.ArRoom:
                        BuildActionBubble(pos, envIndex: -1, title: "Stanza AR", icon: "view_in_ar",
                            tint: new Color(0.24f, 0.27f, 0.34f, 0.78f), style: VisionSurfaceStyle.Frosted,
                            onClick: () =>
                            {
                                if (m_IsGrabbing)
                                {
                                    if (m_GrabHoveredTrash) DeleteGrabbedItem();
                                    else DropGrabbedItem();
                                    return;
                                }
                                PickEnvironmentBubble(-1);
                            });
                        break;
                    default:
                        BuildActionBubble(pos, envIndex: -2, title: "Aggiungi", icon: "add",
                            tint: new Color(0.18f, 0.44f, 0.72f, 0.92f), style: VisionSurfaceStyle.Glossy,
                            onClick: () =>
                            {
                                if (m_IsGrabbing)
                                {
                                    if (m_GrabHoveredTrash) DeleteGrabbedItem();
                                    else DropGrabbedItem();
                                    return;
                                }
                                OpenPolyHavenCategories();
                            });
                        break;
                }
            }
        }

        void BuildEnvFolderBubbles(Vector2 panelSize, float gridCenterY)
        {
            var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId);
            var envItems = new List<(int envIndex, SavedEnvironment entry)>();
            if (folder != null)
            {
                for (var i = 0; i < folder.ItemIds.Count; i++)
                {
                    var idx = EnvironmentLibraryStore.IndexOfId(folder.ItemIds[i]);
                    if (idx >= 0)
                        envItems.Add((idx, EnvironmentLibraryStore.Get(idx)));
                }
            }

            var total = envItems.Count + 1;
            m_EnvTotalPages = HoneycombPages(total);
            m_EnvFolderPage = Mathf.Clamp(m_EnvFolderPage, 0, m_EnvTotalPages - 1);
            var start = m_EnvFolderPage * k_HoneycombPerPage;
            var countOnPage = Mathf.Min(k_HoneycombPerPage, total - start);

            for (var slot = 0; slot < countOnPage; slot++)
            {
                var globalIndex = start + slot;
                var pos = EnvironmentBubblePosition(slot, countOnPage) + new Vector2(0f, gridCenterY);
                if (globalIndex < envItems.Count)
                {
                    var (envIdx, entry) = envItems[globalIndex];
                    BuildMyEnvBubble(pos, envIdx, entry, inFolderView: true, editableIndex: globalIndex);
                }
                else
                {
                    BuildActionBubble(pos, envIndex: -2, title: "Aggiungi", icon: "add",
                        tint: new Color(0.18f, 0.44f, 0.72f, 0.92f), style: VisionSurfaceStyle.Glossy,
                        onClick: () =>
                        {
                            if (m_IsGrabbing)
                            {
                                if (m_GrabHoveredTrash) DeleteGrabbedItem();
                                else DropGrabbedItem();
                                return;
                            }
                            OpenEnvFolderPicker(m_OpenEnvFolderId);
                        });
                }
            }

            BuildEnvPagingArrows(panelSize, gridCenterY, m_EnvFolderPage, m_EnvTotalPages);
        }

        void BuildEnvFolderPickerBubbles(Vector2 panelSize, float gridCenterY)
        {
            var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId);
            var entries = EnvironmentLibraryStore.Entries;
            var total = entries.Count;
            if (total == 0)
            {
                m_EnvTotalPages = 1;
                return;
            }

            m_EnvTotalPages = HoneycombPages(total);
            m_EnvFolderPage = Mathf.Clamp(m_EnvFolderPage, 0, m_EnvTotalPages - 1);
            var start = m_EnvFolderPage * k_HoneycombPerPage;
            var countOnPage = Mathf.Min(k_HoneycombPerPage, total - start);

            for (var slot = 0; slot < countOnPage; slot++)
            {
                var envIdx = start + slot;
                var entry = entries[envIdx];
                var pos = EnvironmentBubblePosition(slot, countOnPage) + new Vector2(0f, gridCenterY);
                BuildEnvFolderPickerBubble(pos, entry, folder != null && folder.ItemIds.Contains(entry.Id));
            }

            BuildEnvPagingArrows(panelSize, gridCenterY, m_EnvFolderPage, m_EnvTotalPages);
        }

        void BuildEnvFolderPickerBubble(Vector2 pos, SavedEnvironment entry, bool isInFolder)
        {
            var cell = M3.Group($"Environment {entry.Title}", m_EnvironmentsGrid, pos,
                new Vector2(k_EnvCellWidth, k_EnvCellHeight));
            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

            if (entry.IsProceduralCinema)
            {
                var cinemaSwatch = EnvironmentManager.GetCinemaColorPreset(EnvironmentManager.CurrentCinemaColorIndex).SwatchColor;
                var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), cinemaSwatch,
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                    rimStrength: 0.95f, sheenStrength: 1.0f);
                M3.Icon("Icon", tile.rectTransform, "movie", 36f, Vector2.zero, Color.white);
            }
            else
            {
                var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), new Color(0.20f, 0.36f, 0.56f, 0.92f),
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                    rimStrength: 0.95f, sheenStrength: 1.0f);
                M3.Icon("Icon", tile.rectTransform, "landscape", 34f, Vector2.zero, Color.white);

                var rawImg = M3.RoundedScreen("Preview", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), M3Theme.k_ShapeFull,
                    raycastTarget: false, rimStrength: 0.92f, sheenStrength: 0.55f);
                rawImg.gameObject.SetActive(false);
                RegisterEnvThumb(entry.Id, rawImg);
                if (Application.isPlaying)
                    PolyHavenService.Instance.RequestThumbnail(entry.Id, OnEnvThumbnailLoaded);
            }

            var addedBadge = M3.Surface("Added Badge", cell, new Vector2(28f, 42f), new Vector2(24f, 24f),
                new Color(0.18f, 0.72f, 0.40f, 0.98f), M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Glossy);
            M3.Icon("Check", addedBadge.rectTransform, "check", 15f, Vector2.zero, Color.white);
            addedBadge.gameObject.SetActive(isInFolder);

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            var capturedId = entry.Id;
            button.onClick.AddListener(() =>
            {
                if (Time.unscaledTime - m_FolderOpenedAt < k_FolderPickGuardSeconds || string.IsNullOrEmpty(m_OpenEnvFolderId))
                    return;
                m_SuppressFolderChangeRebuild = true;
                var added = SpatialFolderStore.ToggleItemInFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId, capturedId);
                m_SuppressFolderChangeRebuild = false;
                addedBadge.gameObject.SetActive(added);
            });
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);
            BuildBubbleLabel(cell, entry.Title);
        }

        static readonly Vector2[] k_EnvMiniPreviewOffsets =
        {
            new(-15f, 15f),
            new(15f, 15f),
            new(-15f, -15f),
            new(15f, -15f),
        };

        void BuildEnvFolderBubble(Vector2 pos, SpatialFolder folder, int editableIndex)
        {
            var cell = M3.Group($"EnvironmentFolder {folder.Name}", m_EnvironmentsGrid, pos,
                new Vector2(k_EnvCellWidth, k_EnvCellHeight));

            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

            var activeRing = M3.Surface("Active Ring", cell, new Vector2(0f, 14f), new Vector2(92f, 92f),
                Color.white, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.OutlineRing,
                rimStrength: 3.0f, sheenStrength: 0f);
            activeRing.enabled = false;

            var backing = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), new Color(0.22f, 0.28f, 0.40f, 0.74f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Frosted,
                rimStrength: 1.15f, sheenStrength: 1.0f);
            var preview = M3.Group("FolderPreview", backing.rectTransform, Vector2.zero, new Vector2(64f, 64f));

            var shown = 0;
            for (var i = 0; i < folder.ItemIds.Count && shown < 4; i++)
            {
                var idx = EnvironmentLibraryStore.IndexOfId(folder.ItemIds[i]);
                if (idx < 0)
                    continue;
                var member = EnvironmentLibraryStore.Get(idx);
                var offset = k_EnvMiniPreviewOffsets[shown];
                if (member.IsProceduralCinema)
                {
                    var swatch = EnvironmentManager.GetCinemaColorPreset(EnvironmentManager.CurrentCinemaColorIndex).SwatchColor;
                    var mini = M3.Surface($"Mini {shown}", preview, offset, new Vector2(26f, 26f), swatch,
                        M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                        rimStrength: 0.75f, sheenStrength: 0.85f);
                    M3.Icon("MiniIcon", mini.rectTransform, "movie", 14f, Vector2.zero, Color.white);
                }
                else
                {
                    var mini = M3.Surface($"Mini {shown}", preview, offset, new Vector2(26f, 26f),
                        new Color(0.20f, 0.36f, 0.56f, 0.92f), M3Theme.k_ShapeFull, raycastTarget: false,
                        style: VisionSurfaceStyle.Glossy, rimStrength: 0.75f, sheenStrength: 0.85f);
                    M3.Icon("MiniIcon", mini.rectTransform, "landscape", 13f, Vector2.zero, Color.white);
                    var raw = M3.RoundedScreen("Preview", preview, offset, new Vector2(26f, 26f),
                        M3Theme.k_ShapeFull, raycastTarget: false, rimStrength: 0.8f, sheenStrength: 0.4f);
                    raw.gameObject.SetActive(false);
                    RegisterEnvThumb(member.Id, raw);
                    if (Application.isPlaying)
                        PolyHavenService.Instance.RequestThumbnail(member.Id, OnEnvThumbnailLoaded);
                }
                shown++;
            }

            if (shown == 0)
                CreateProceduralSpriteIcon("EmptyFolderIcon", preview, M3Shapes.Folder, 36f, new Color(1f, 1f, 1f, 0.85f));

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            var capturedFolderId = folder.Id;
            var capturedPos = pos;
            button.onClick.AddListener(() =>
            {
                if (m_IsGrabbing)
                {
                    if (m_GrabHoveredTrash) DeleteGrabbedItem();
                    else DropGrabbedItem();
                    return;
                }
                if (Time.unscaledTime - m_EnvShownAt < k_EnvPickGuardSeconds)
                    return;
                if (m_EnvManageMode)
                    BeginGrab(capturedFolderId, isEnvironment: true);
                else
                    OpenEnvFolder(capturedFolderId, capturedPos);
            });
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

            BuildBubbleLabel(cell, folder.Name);

            var activeDot = M3.Surface("Active", cell, new Vector2(0f, -53f), new Vector2(14f, 4f), M3Theme.Primary,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure).gameObject;
            activeDot.SetActive(false);

            m_EnvBubbles.Add(new EnvironmentBubbleRecord
            {
                AssetId = folder.Id,
                EnvIndex = -99,
                EditableIndex = editableIndex,
                InFolderView = false,
                Cell = cell,
                SlotPos = pos,
                ActiveRing = activeRing,
                ActiveDot = activeDot,
            });
        }

        void BuildMyEnvBubble(Vector2 pos, int envIndex, SavedEnvironment entry, bool inFolderView, int editableIndex)
        {
            var cell = M3.Group($"Environment {entry.Title}", m_EnvironmentsGrid, pos,
                new Vector2(k_EnvCellWidth, k_EnvCellHeight));

            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

            var activeRing = M3.Surface("Active Ring", cell, new Vector2(0f, 14f), new Vector2(92f, 92f),
                Color.white, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.OutlineRing,
                rimStrength: 3.0f, sheenStrength: 0f);
            activeRing.enabled = false;

            if (entry.IsProceduralCinema)
            {
                var cinemaSwatch = EnvironmentManager.GetCinemaColorPreset(EnvironmentManager.CurrentCinemaColorIndex).SwatchColor;
                var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), cinemaSwatch,
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                    rimStrength: 0.95f, sheenStrength: 1.0f);
                M3.Icon("Icon", tile.rectTransform, "movie", 36f, Vector2.zero, Color.white);
            }
            else
            {
                var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), new Color(0.20f, 0.36f, 0.56f, 0.92f),
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                    rimStrength: 0.95f, sheenStrength: 1.0f);
                M3.Icon("Icon", tile.rectTransform, "landscape", 34f, Vector2.zero, Color.white);

                var rawImg = M3.RoundedScreen("Preview", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), M3Theme.k_ShapeFull,
                    raycastTarget: false, rimStrength: 0.92f, sheenStrength: 0.55f);
                rawImg.gameObject.SetActive(false);
                RegisterEnvThumb(entry.Id, rawImg);
                if (Application.isPlaying)
                    PolyHavenService.Instance.RequestThumbnail(entry.Id, OnEnvThumbnailLoaded);

                if (!(inFolderView ? m_EnvFolderManageMode : m_EnvManageMode))
                    BuildDownloadStatusOverlay(cell, entry.Id, showInstalledCheck: false);
            }

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            var capturedEnvIndex = envIndex;
            var capturedId = entry.Id;
            button.onClick.AddListener(() =>
            {
                if (m_IsGrabbing)
                {
                    if (m_GrabHoveredTrash) DeleteGrabbedItem();
                    else DropGrabbedItem();
                    return;
                }
                if (inFolderView ? m_EnvFolderManageMode : m_EnvManageMode)
                {
                    BeginGrab(capturedId, isEnvironment: true);
                }
                else
                {
                    PickEnvironmentBubble(capturedEnvIndex);
                }
            });
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

            BuildBubbleLabel(cell, entry.Title);

            var activeDot = M3.Surface("Active", cell, new Vector2(0f, -53f), new Vector2(14f, 4f), M3Theme.Primary,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure).gameObject;
            activeDot.SetActive(false);

            m_EnvBubbles.Add(new EnvironmentBubbleRecord
            {
                AssetId = entry.Id,
                EnvIndex = envIndex,
                EditableIndex = editableIndex,
                InFolderView = inFolderView,
                Cell = cell,
                SlotPos = pos,
                ActiveRing = activeRing,
                ActiveDot = activeDot,
            });
        }

        void BuildActionBubble(Vector2 pos, int envIndex, string title, string icon, Color tint,
            VisionSurfaceStyle style, Action onClick)
        {
            var cell = M3.Group($"Environment {title}", m_EnvironmentsGrid, pos,
                new Vector2(k_EnvCellWidth, k_EnvCellHeight));
            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            var activeRing = M3.Surface("Active Ring", cell, new Vector2(0f, 14f), new Vector2(92f, 92f),
                Color.white, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.OutlineRing,
                rimStrength: 3.0f, sheenStrength: 0f);
            activeRing.enabled = false;

            var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), tint, M3Theme.k_ShapeFull, raycastTarget: false,
                style: style, rimStrength: 0.92f, sheenStrength: 0.90f);
            M3.Icon("Icon", tile.rectTransform, icon, 34f, Vector2.zero, Color.white);

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            button.onClick.AddListener(() => onClick?.Invoke());
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

            BuildBubbleLabel(cell, title);

            var activeDot = M3.Surface("Active", cell, new Vector2(0f, -53f), new Vector2(14f, 4f), M3Theme.Primary,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure).gameObject;
            activeDot.SetActive(false);

            m_EnvBubbles.Add(new EnvironmentBubbleRecord
            {
                AssetId = null,
                EnvIndex = envIndex,
                EditableIndex = -1,
                Cell = cell,
                SlotPos = pos,
                ActiveRing = activeRing,
                ActiveDot = activeDot,
            });
        }

        void BuildCategoryBubbles(float gridCenterY)
        {
            var categories = PolyHavenClient.BuildCategorySummaries(m_PolyHavenCatalog);
            var total = categories.Count + 1;

            var builtInPos = EnvironmentBubblePosition(0, total) + new Vector2(0f, gridCenterY);
            BuildBuiltInCategoryBubble(builtInPos);

            for (var i = 0; i < categories.Count; i++)
            {
                var cat = categories[i];
                var pos = EnvironmentBubblePosition(i + 1, total) + new Vector2(0f, gridCenterY);
                var cell = M3.Group($"Category {cat.Slug}", m_EnvironmentsGrid, pos,
                    new Vector2(k_EnvCellWidth, k_EnvCellHeight));

                var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                    M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

                var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), cat.Tint, M3Theme.k_ShapeFull,
                    raycastTarget: false, style: VisionSurfaceStyle.Glossy, rimStrength: 0.95f, sheenStrength: 1.0f);
                M3.Icon("Icon", tile.rectTransform, cat.Icon, 34f, Vector2.zero, Color.white);

                if (!string.IsNullOrEmpty(cat.RepresentativeAssetId))
                {
                    var rawImg = M3.RoundedScreen("Preview", cell, new Vector2(0f, 14f),
                        new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), M3Theme.k_ShapeFull,
                        raycastTarget: false, rimStrength: 0.92f, sheenStrength: 0.55f);
                    rawImg.gameObject.SetActive(false);
                    RegisterEnvThumb(cat.RepresentativeAssetId, rawImg);
                    if (Application.isPlaying)
                        PolyHavenService.Instance.RequestThumbnail(cat.RepresentativeAssetId, OnEnvThumbnailLoaded);
                }

                var countLabel = cat.Count > 0 ? cat.Count.ToString() : (m_CatalogFetching ? "..." : "•");
                var badge = M3.Surface("Count Badge", cell, new Vector2(26f, 42f), new Vector2(38f, 22f),
                    new Color(0.08f, 0.10f, 0.14f, 0.88f), M3Theme.k_ShapeFull, raycastTarget: false,
                    style: VisionSurfaceStyle.Frosted);
                var badgeTxt = M3.Text("Count", badge.rectTransform, countLabel, M3Theme.Type.LabelLarge,
                    Vector2.zero, new Vector2(34f, 20f), Color.white);
                badgeTxt.textWrappingMode = TextWrappingModes.NoWrap;

                var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
                var button = cell.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = hitTarget;
                var capturedCat = cat;
                button.onClick.AddListener(() => OpenPolyHavenCategory(capturedCat));
                cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

                BuildBubbleLabel(cell, cat.DisplayNameIt);
            }
        }

        void BuildBuiltInCategoryBubble(Vector2 pos)
        {
            var cell = M3.Group("Category BuiltIn", m_EnvironmentsGrid, pos,
                new Vector2(k_EnvCellWidth, k_EnvCellHeight));
            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);
            var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), new Color(0.24f, 0.42f, 0.72f, 0.94f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                rimStrength: 0.95f, sheenStrength: 1.0f);
            M3.Icon("Icon", tile.rectTransform, "auto_awesome", 34f, Vector2.zero, Color.white);

            var countBadge = M3.Surface("Count Badge", cell, new Vector2(26f, 42f), new Vector2(34f, 22f),
                new Color(0.08f, 0.10f, 0.14f, 0.88f), M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Frosted);
            var countTxt = M3.Text("Count", countBadge.rectTransform, EnvironmentLibraryStore.BuiltInCatalog.Count.ToString(),
                M3Theme.Type.LabelLarge, Vector2.zero, new Vector2(30f, 20f), Color.white);
            countTxt.textWrappingMode = TextWrappingModes.NoWrap;

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            button.onClick.AddListener(OpenBuiltInRestore);
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);
            BuildBubbleLabel(cell, "Predefiniti");
        }

        void OpenBuiltInRestore()
        {
            ClearGrab();
            m_EnvMode = EnvPickerMode.BuiltInRestore;
            m_EnvBrowsePage = 0;
            m_EnvStatusMessage = "";
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            RebuildEnvironmentsGrid();
        }

        void BuildBuiltInRestoreBubbles(Vector2 panelSize, float gridCenterY)
        {
            var items = EnvironmentLibraryStore.BuiltInCatalog;
            var total = items.Count;
            m_EnvTotalPages = HoneycombPages(Mathf.Max(1, total));
            m_EnvBrowsePage = Mathf.Clamp(m_EnvBrowsePage, 0, m_EnvTotalPages - 1);
            var start = m_EnvBrowsePage * k_HoneycombPerPage;
            var countOnPage = Mathf.Min(k_HoneycombPerPage, total - start);

            for (var slot = 0; slot < countOnPage; slot++)
            {
                var entry = items[start + slot];
                var pos = EnvironmentBubblePosition(slot, countOnPage) + new Vector2(0f, gridCenterY);
                var cell = M3.Group($"BuiltInEnv {entry.Title}", m_EnvironmentsGrid, pos,
                    new Vector2(k_EnvCellWidth, k_EnvCellHeight));
                var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                    M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

                if (entry.IsProceduralCinema)
                {
                    var swatch = EnvironmentManager.GetCinemaColorPreset(EnvironmentManager.CurrentCinemaColorIndex).SwatchColor;
                    var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                        new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), swatch,
                        M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                        rimStrength: 0.95f, sheenStrength: 1.0f);
                    M3.Icon("Icon", tile.rectTransform, "movie", 36f, Vector2.zero, Color.white);
                }
                else
                {
                    var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                        new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), new Color(0.20f, 0.36f, 0.56f, 0.92f),
                        M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                        rimStrength: 0.95f, sheenStrength: 1.0f);
                    M3.Icon("Icon", tile.rectTransform, "landscape", 34f, Vector2.zero, Color.white);
                    var rawImg = M3.RoundedScreen("Preview", cell, new Vector2(0f, 14f),
                        new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), M3Theme.k_ShapeFull,
                        raycastTarget: false, rimStrength: 0.92f, sheenStrength: 0.55f);
                    rawImg.gameObject.SetActive(false);
                    RegisterEnvThumb(entry.Id, rawImg);
                    if (Application.isPlaying)
                        PolyHavenService.Instance.RequestThumbnail(entry.Id, OnEnvThumbnailLoaded);
                }

                var addedBadge = M3.Surface("Added Badge", cell, new Vector2(28f, 42f), new Vector2(24f, 24f),
                    new Color(0.18f, 0.72f, 0.40f, 0.98f), M3Theme.k_ShapeFull, raycastTarget: false,
                    style: VisionSurfaceStyle.Glossy);
                M3.Icon("Check", addedBadge.rectTransform, "check", 15f, Vector2.zero, Color.white);
                addedBadge.gameObject.SetActive(EnvironmentLibraryStore.Contains(entry.Id));

                var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
                var button = cell.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = hitTarget;
                var captured = entry;
                button.onClick.AddListener(() =>
                {
                    if (EnvironmentLibraryStore.Contains(captured.Id))
                    {
                        RemoveSavedEnvironment(captured.Id);
                        addedBadge.gameObject.SetActive(false);
                        m_EnvStatusMessage = $"{captured.Title} rimosso";
                    }
                    else
                    {
                        EnvironmentLibraryStore.RestoreBuiltIn(captured.Id);
                        addedBadge.gameObject.SetActive(true);
                        m_EnvStatusMessage = $"{captured.Title} ripristinato";
                    }
                    RebuildEnvironmentsGrid();
                });
                cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);
                BuildBubbleLabel(cell, entry.Title);
            }

            BuildEnvPagingArrows(panelSize, gridCenterY, m_EnvBrowsePage, m_EnvTotalPages);
        }

        void BuildPolyHavenBrowseBubbles(Vector2 panelSize, float gridCenterY)
        {
            var items = GetBrowseResults();
            if (items.Count == 0)
            {
                m_EnvTotalPages = 1;
                m_EnvBrowsePage = 0;
                var msg = m_CatalogFetching
                    ? "Caricamento catalogo Poly Haven..."
                    : (!string.IsNullOrEmpty(m_EnvSearchQuery)
                        ? $"Nessun risultato per \"{m_EnvSearchQuery}\""
                        : "Nessun ambiente disponibile in questa categoria");
                var emptyText = M3.Text("Browse Empty", m_EnvironmentsGrid, msg, M3Theme.Type.BodyLarge,
                    new Vector2(0f, gridCenterY), new Vector2(panelSize.x - 80f, 60f), M3Theme.OnSurface);
                emptyText.alignment = TextAlignmentOptions.Center;
                return;
            }

            m_EnvTotalPages = Mathf.Max(1, (items.Count + k_EnvBrowsePerPage - 1) / k_EnvBrowsePerPage);
            m_EnvBrowsePage = Mathf.Clamp(m_EnvBrowsePage, 0, m_EnvTotalPages - 1);
            var start = m_EnvBrowsePage * k_EnvBrowsePerPage;
            var countOnPage = Mathf.Min(k_EnvBrowsePerPage, items.Count - start);

            for (var slot = 0; slot < countOnPage; slot++)
            {
                var asset = items[start + slot];
                var pos = EnvironmentBubblePosition(slot, countOnPage) + new Vector2(0f, gridCenterY);
                BuildPolyHavenAssetBubble(pos, asset);
            }

            BuildEnvPagingArrows(panelSize, gridCenterY, m_EnvBrowsePage, m_EnvTotalPages);
        }

        void BuildPolyHavenAssetBubble(Vector2 pos, PolyHavenAssetEntry asset)
        {
            var cell = M3.Group($"PolyHaven {asset.Id}", m_EnvironmentsGrid, pos,
                new Vector2(k_EnvCellWidth, k_EnvCellHeight));

            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

            var activeRing = M3.Surface("Active Ring", cell, new Vector2(0f, 14f), new Vector2(92f, 92f),
                Color.white, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.OutlineRing,
                rimStrength: 3.0f, sheenStrength: 0f);
            activeRing.enabled = false;

            var tile = M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), new Color(0.18f, 0.30f, 0.46f, 0.92f),
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                rimStrength: 0.95f, sheenStrength: 1.0f);
            M3.Icon("Icon", tile.rectTransform, "landscape", 34f, Vector2.zero, Color.white);

            var rawImg = M3.RoundedScreen("Preview", cell, new Vector2(0f, 14f),
                new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), M3Theme.k_ShapeFull,
                raycastTarget: false, rimStrength: 0.92f, sheenStrength: 0.55f);
            rawImg.gameObject.SetActive(false);
            RegisterEnvThumb(asset.Id, rawImg);
            if (Application.isPlaying)
                PolyHavenService.Instance.RequestThumbnail(asset.Id, OnEnvThumbnailLoaded);

            BuildDownloadStatusOverlay(cell, asset.Id, showInstalledCheck: true);

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            var capturedAsset = asset;
            button.onClick.AddListener(() => PickPolyHavenAssetBubble(capturedAsset));
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

            BuildBubbleLabel(cell, asset.Name);

            var activeDot = M3.Surface("Active", cell, new Vector2(0f, -53f), new Vector2(14f, 4f), M3Theme.Primary,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure).gameObject;
            activeDot.SetActive(false);

            m_EnvBubbles.Add(new EnvironmentBubbleRecord
            {
                AssetId = asset.Id,
                EnvIndex = EnvironmentLibraryStore.IndexOfId(asset.Id),
                ActiveRing = activeRing,
                ActiveDot = activeDot,
            });
        }

        void BuildDownloadStatusOverlay(RectTransform cell, string assetId, bool showInstalledCheck)
        {
            var progress = 0f;
            var isDownloading = Application.isPlaying &&
                                PolyHavenService.Instance.TryGetDownloadProgress(assetId, out progress);
            var isCached = EnvironmentLibraryStore.IsPanoramaCached(assetId);
            var isSaved = EnvironmentLibraryStore.Contains(assetId);

            if (isCached && isSaved && showInstalledCheck)
            {
                var checkBadge = M3.Surface("Installed Badge", cell, new Vector2(28f, 42f), new Vector2(24f, 24f),
                    M3Theme.Primary, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy);
                M3.Icon("Check", checkBadge.rectTransform, "check", 15f, Vector2.zero, Color.white);
                m_EnvDownloadedBadges[assetId] = checkBadge.gameObject;
            }
            else if (!isCached)
            {
                var dlBadge = M3.Surface("Download Badge", cell, new Vector2(28f, 42f), new Vector2(24f, 24f),
                    new Color(0.10f, 0.14f, 0.22f, 0.88f), M3Theme.k_ShapeFull, raycastTarget: false,
                    style: VisionSurfaceStyle.Frosted);
                M3.Icon("DL", dlBadge.rectTransform, "cloud_download", 14f, Vector2.zero, Color.white);
                dlBadge.gameObject.SetActive(!isDownloading);
                m_EnvDownloadedBadges[assetId] = dlBadge.gameObject;
            }

            var progBg = M3.Surface("Progress Pill", cell, new Vector2(0f, 14f), new Vector2(64f, 26f),
                new Color(0.06f, 0.10f, 0.18f, 0.90f), M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Frosted);
            var progTxt = M3.Text("Progress Text", progBg.rectTransform,
                isDownloading ? $"{Mathf.RoundToInt(progress * 100f)}%" : "",
                M3Theme.Type.LabelLarge, Vector2.zero, new Vector2(60f, 22f), Color.white);
            progTxt.textWrappingMode = TextWrappingModes.NoWrap;
            progBg.gameObject.SetActive(isDownloading);
            m_EnvProgressBadges[assetId] = progBg.gameObject;
            m_EnvProgressLabels[assetId] = progTxt;
        }

        static void BuildBubbleLabel(RectTransform cell, string title)
        {
            var label = M3.TextWithShadow("Name", cell, title, M3Theme.Type.LabelLarge, new Vector2(0f, -39f),
                new Vector2(k_EnvCellWidth + 6f, 24f), Color.white);
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.enableAutoSizing = true;
            label.fontSizeMin = 10.5f;
            label.fontSizeMax = 13.5f;
        }

        void BuildEnvPagingArrows(Vector2 panelSize, float gridCenterY, int page, int totalPages)
        {
            if (totalPages <= 1)
                return;
            var x = panelSize.x * 0.5f - k_Padding - k_ArrowSize * 0.5f;
            m_EnvPrevious = M3.IconButton("Previous Environments", m_EnvironmentsGrid, "chevron_left",
                M3Button.Variant.Tonal, new Vector2(-x, gridCenterY), () => TurnEnvironments(-1));
            m_EnvNext = M3.IconButton("Next Environments", m_EnvironmentsGrid, "chevron_right",
                M3Button.Variant.Tonal, new Vector2(x, gridCenterY), () => TurnEnvironments(1));
            m_EnvPrevious.Interactable = page > 0;
            m_EnvNext.Interactable = page < totalPages - 1;
        }

        void OpenPolyHavenCategories()
        {
            ClearGrab();
            m_EnvManageMode = false;
            m_EnvMode = EnvPickerMode.PolyHavenCategories;
            m_SelectedCategoryApiName = null;
            m_SelectedCategoryTitleIt = null;
            m_EnvSearchQuery = "";
            m_EnvStatusMessage = "";
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            SyncTrashBar();
            EnsurePolyHavenCatalogLoaded();
            RebuildEnvironmentsGrid();
        }

        void OpenPolyHavenCategory(PolyHavenCategoryInfo cat)
        {
            m_EnvMode = EnvPickerMode.PolyHavenBrowse;
            m_SelectedCategoryApiName = cat.ApiName;
            m_SelectedCategoryTitleIt = cat.DisplayNameIt;
            m_EnvBrowsePage = 0;
            m_EnvStatusMessage = "";
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            EnsurePolyHavenCatalogLoaded();
            RebuildEnvironmentsGrid();
        }

        void OnEnvBackClicked()
        {
            m_SearchKeyboard?.Hide();
            if (m_EnvMode == EnvPickerMode.FolderView)
            {
                CloseEnvFolder();
                return;
            }
            if (m_EnvMode == EnvPickerMode.FolderPicker)
            {
                CloseEnvFolderPicker();
                return;
            }
            if (m_EnvMode == EnvPickerMode.PolyHavenBrowse || m_EnvMode == EnvPickerMode.BuiltInRestore)
            {
                m_EnvMode = EnvPickerMode.PolyHavenCategories;
                m_SelectedCategoryApiName = null;
                m_SelectedCategoryTitleIt = null;
                m_EnvSearchQuery = "";
                m_EnvStatusMessage = "";
                m_NextEnvTransition = GridTransitionKind.SwitchView;
                RebuildEnvironmentsGrid();
                return;
            }
            if (m_EnvMode == EnvPickerMode.CinemaColors && !string.IsNullOrEmpty(m_OpenEnvFolderId))
            {
                m_EnvMode = EnvPickerMode.FolderView;
                m_EnvSearchQuery = "";
                m_EnvStatusMessage = "";
                m_NextEnvTransition = GridTransitionKind.SwitchView;
                RebuildEnvironmentsGrid();
                return;
            }
            m_EnvMode = EnvPickerMode.MyEnvironments;
            m_EnvSearchQuery = "";
            m_EnvStatusMessage = "";
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            RebuildEnvironmentsGrid();
        }

        void ToggleEnvManageMode()
        {
            m_EnvManageMode = !m_EnvManageMode;
            if (!m_EnvManageMode)
                ClearGrab();
            SyncTrashBar();
            RebuildEnvironmentsGrid();
        }

        void RemoveSavedEnvironment(string assetId)
        {
            if (string.IsNullOrEmpty(assetId))
                return;
            var wasActive = EnvironmentManager.IsIsolated &&
                            string.Equals(EnvironmentManager.CurrentId, assetId, StringComparison.Ordinal);
            m_SuppressFolderChangeRebuild = true;
            SpatialFolderStore.RemoveItemFromAllFolders(SpatialFolderScope.Environments, assetId);
            m_SuppressFolderChangeRebuild = false;
            m_EnvRootOrderedIds.Remove(assetId);
            SaveEnvOrder();
            EnvironmentLibraryStore.Remove(assetId);
            if (wasActive)
                EnvironmentManager.SetIsolatedGlobal(false);
        }

        void EnsurePolyHavenCatalogLoaded()
        {
            if (!Application.isPlaying)
                return;
            var svc = PolyHavenService.Instance;
            if (svc.IsCatalogLoaded)
            {
                m_PolyHavenCatalog = svc.CachedCatalog;
                m_CatalogFetching = false;
                return;
            }
            if (m_CatalogFetching)
                return;
            m_CatalogFetching = true;
            m_EnvStatusMessage = "Connessione a Poly Haven...";
            svc.FetchCatalog((catalog, error) =>
            {
                m_CatalogFetching = false;
                m_PolyHavenCatalog = catalog;
                m_EnvStatusMessage = string.IsNullOrEmpty(error) ? "" : error;
                if (m_EnvironmentsShown && m_EnvMode != EnvPickerMode.MyEnvironments)
                    RebuildEnvironmentsGrid();
            });
        }

        void OpenSearchKeyboard()
        {
            EnsurePolyHavenCatalogLoaded();
            if (m_SearchKeyboard == null)
            {
                m_SearchKeyboard = EnvironmentSearchKeyboard.Create(
                    transform.parent,
                    ResolveHeadTransform,
                    OnEnvSearchQueryChanged);
            }
            m_SearchKeyboard.SetQuery(m_EnvSearchQuery);
            m_SearchKeyboard.Show();
        }

        Transform ResolveHeadTransform()
        {
            var fusion = FindAnyObjectByType<HeadPoseFusion>();
            if (fusion != null)
                return fusion.transform;
            return Camera.main != null ? Camera.main.transform : null;
        }

        void OnEnvSearchQueryChanged(string query)
        {
            m_EnvSearchQuery = query ?? "";
            m_EnvBrowsePage = 0;
            if (!string.IsNullOrWhiteSpace(m_EnvSearchQuery) && m_EnvMode == EnvPickerMode.PolyHavenCategories)
                m_EnvMode = EnvPickerMode.PolyHavenBrowse;
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
        }

        void ClearEnvSearch()
        {
            m_EnvSearchQuery = "";
            m_EnvBrowsePage = 0;
            m_SearchKeyboard?.SetQuery("");
            if (m_EnvironmentsShown)
                RebuildEnvironmentsGrid();
        }

        void OpenFolderRenameKeyboard(SpatialFolderScope scope, string folderId)
        {
            var folder = SpatialFolderStore.GetFolder(scope, folderId);
            if (folder == null)
                return;
            m_RenamingScope = scope;
            m_RenamingFolderId = folderId;
            if (m_FolderRenameKeyboard == null)
            {
                m_FolderRenameKeyboard = EnvironmentSearchKeyboard.Create(
                    transform.parent,
                    ResolveHeadTransform,
                    OnFolderRenameChanged,
                    onSubmit: OnFolderRenameSubmitted,
                    submitLabel: "Salva");
            }
            m_FolderRenameKeyboard.SetQuery(folder.Name);
            m_FolderRenameKeyboard.Show();
        }

        void OnFolderRenameChanged(string text)
        {
            if (string.IsNullOrEmpty(m_RenamingFolderId) || string.IsNullOrWhiteSpace(text))
                return;
            m_SuppressFolderChangeRebuild = true;
            var changed = SpatialFolderStore.RenameFolder(m_RenamingScope, m_RenamingFolderId, text);
            m_SuppressFolderChangeRebuild = false;
            if (changed)
                UpdateOpenFolderTitleInPlace();
        }

        void OnFolderRenameSubmitted(string text)
        {
            if (!string.IsNullOrEmpty(m_RenamingFolderId) && !string.IsNullOrWhiteSpace(text))
                SpatialFolderStore.RenameFolder(m_RenamingScope, m_RenamingFolderId, text);
            m_FolderRenameKeyboard?.Hide();
        }

        void UpdateOpenFolderTitleInPlace()
        {
            var folder = SpatialFolderStore.GetFolder(m_RenamingScope, m_RenamingFolderId);
            if (folder == null)
                return;
            if (m_RenamingScope == SpatialFolderScope.Apps && m_AppHeader != null)
            {
                var t = m_AppHeader.Find("Folder Title Pill/Folder Title")?.GetComponent<TMP_Text>();
                if (t != null)
                    t.text = folder.Name;
            }
            else if (m_RenamingScope == SpatialFolderScope.Environments && m_EnvironmentsGrid != null)
            {
                var t = m_EnvironmentsGrid.Find("Env Header/Folder Title Pill/Folder Title")?.GetComponent<TMP_Text>();
                if (t != null)
                    t.text = folder.Name;
            }
        }

        public static Rect ComputeSquareCoverUvRect(int texWidth, int texHeight)
        {
            if (texWidth <= 0 || texHeight <= 0)
                return new Rect(0f, 0f, 1f, 1f);
            if (texWidth > texHeight)
            {
                var uWidth = texHeight / (float)texWidth;
                return new Rect((1f - uWidth) * 0.5f, 0f, uWidth, 1f);
            }
            if (texHeight > texWidth)
            {
                var vHeight = texWidth / (float)texHeight;
                return new Rect(0f, (1f - vHeight) * 0.5f, 1f, vHeight);
            }
            return new Rect(0f, 0f, 1f, 1f);
        }

        void OnEnvThumbnailLoaded(string assetId, Texture2D tex)
        {
            if (tex == null || !m_EnvThumbImages.TryGetValue(assetId, out var list) || list == null)
                return;
            var uv = ComputeSquareCoverUvRect(tex.width, tex.height);
            for (var i = 0; i < list.Count; i++)
            {
                var rawImg = list[i];
                if (rawImg == null)
                    continue;
                rawImg.texture = tex;
                rawImg.uvRect = uv;
                rawImg.gameObject.SetActive(true);
            }
        }

        void OnEnvironmentLibraryChanged()
        {
            if (m_EnvironmentsShown && m_EnvMode == EnvPickerMode.MyEnvironments)
                RebuildEnvironmentsGrid();
        }

        void OnPolyHavenDownloadProgress(string assetId, float progress)
        {
            if (!m_EnvironmentsShown || string.IsNullOrEmpty(assetId))
                return;
            if (m_EnvDownloadedBadges.TryGetValue(assetId, out var dlBadge) && dlBadge != null)
                dlBadge.SetActive(false);
            if (m_EnvProgressBadges.TryGetValue(assetId, out var badge) && badge != null)
                badge.SetActive(true);
            if (m_EnvProgressLabels.TryGetValue(assetId, out var label) && label != null)
                label.text = $"{Mathf.RoundToInt(progress * 100f)}%";
        }

        void OnPolyHavenDownloadFinished(string assetId, bool success, string error)
        {
            if (!m_EnvironmentsShown)
                return;
            if (!success && !string.IsNullOrEmpty(error))
                m_EnvStatusMessage = error;
            else if (success)
                m_EnvStatusMessage = "";
            RebuildEnvironmentsGrid();
        }

        void PickPolyHavenAssetBubble(PolyHavenAssetEntry asset)
        {
            if (Time.unscaledTime - m_EnvShownAt < k_EnvPickGuardSeconds)
                return;
            if (!Application.isPlaying)
                return;

            if (PolyHavenService.Instance.IsDownloading(asset.Id))
                return;

            if (EnvironmentLibraryStore.IsPanoramaCached(asset.Id))
            {
                EnvironmentLibraryStore.AddOrUpdate(asset.Id, asset.Name, asset.TopCategory, asset.ThumbnailUrl);
                EnvironmentManager.SelectEnvironmentByIdGlobal(asset.Id);
                RefreshEnvironmentSelection();
                return;
            }

            m_EnvStatusMessage = $"Download {asset.Name}...";
            OnPolyHavenDownloadProgress(asset.Id, 0.02f);
            PolyHavenService.Instance.DownloadPanorama(asset.Id, null, (id, ok, err) =>
            {
                if (!ok)
                {
                    m_EnvStatusMessage = string.IsNullOrEmpty(err) ? "Download fallito" : err;
                    if (m_EnvironmentsShown)
                        RebuildEnvironmentsGrid();
                    return;
                }
                EnvironmentLibraryStore.AddOrUpdate(asset.Id, asset.Name, asset.TopCategory, asset.ThumbnailUrl);
                EnvironmentManager.SelectEnvironmentByIdGlobal(asset.Id);
                if (m_EnvironmentsShown)
                    RebuildEnvironmentsGrid();
            });
        }

        void PickEnvironmentBubble(int envIndex)
        {
            if (Time.unscaledTime - m_EnvShownAt < k_EnvPickGuardSeconds)
            {
                Debug.Log($"[Environment] Ignored bubble tap {Time.unscaledTime - m_EnvShownAt:F2} s after picker opened");
                return;
            }
            if (envIndex >= 0 && EnvironmentManager.IsPresetProcedural(envIndex))
            {
                OpenCinemaColorPicker(envIndex);
                return;
            }
            if (envIndex < 0)
            {
                if (SettingsPanelHub.CoolingMode)
                {
                    ShowEnvironments(false);
                    var confirm = CoolingConfirmWindow.EnsureInstance(this);
                    if (SettingsPanelHub.HasCoolingExitConfirmHandler)
                        SettingsPanelHub.RequestCoolingExitConfirm(RefreshEnvironmentSelection);
                    else
                        confirm?.OpenExitConfirm(RefreshEnvironmentSelection);
                    return;
                }
                EnvironmentManager.SetIsolatedGlobal(false);
            }
            else
            {
                EnvironmentManager.SelectEnvironmentGlobal(envIndex);
            }
            RefreshEnvironmentSelection();
        }

        public void OpenCinemaColorPicker(int envIndex)
        {
            m_PendingCinemaEnvIndex = envIndex;
            m_EnvMode = EnvPickerMode.CinemaColors;
            m_EnvShownAt = Time.unscaledTime;
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            RebuildEnvironmentsGrid();
        }

        public void PickCinemaColorBubble(int colorIndex)
        {
            var envIdx = m_PendingCinemaEnvIndex >= 0
                ? m_PendingCinemaEnvIndex
                : EnvironmentLibraryStore.IndexOfId(EnvironmentLibraryStore.ProceduralCinemaId);
            m_PendingCinemaEnvIndex = -1;
            m_EnvMode = !string.IsNullOrEmpty(m_OpenEnvFolderId)
                ? EnvPickerMode.FolderView
                : EnvPickerMode.MyEnvironments;
            m_NextEnvTransition = GridTransitionKind.SwitchView;
            EnvironmentManager.SelectCinemaWithColorGlobal(envIdx, colorIndex);
            RebuildEnvironmentsGrid();
        }

        void BuildCinemaColorBubbles(float gridCenterY)
        {
            var total = EnvironmentManager.CinemaColorCount;
            var currentColor = EnvironmentManager.CurrentCinemaColorIndex;
            for (var i = 0; i < total; i++)
            {
                var preset = EnvironmentManager.GetCinemaColorPreset(i);
                var pos = EnvironmentBubblePosition(i, total) + new Vector2(0f, gridCenterY);
                var cell = M3.Group($"CinemaColor {preset.Name}", m_EnvironmentsGrid, pos,
                    new Vector2(k_EnvCellWidth, k_EnvCellHeight));

                var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                    M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

                var activeRing = M3.Surface("Active Ring", cell, new Vector2(0f, 14f), new Vector2(92f, 92f),
                    Color.white, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.OutlineRing,
                    rimStrength: 3.0f, sheenStrength: 0f);
                activeRing.enabled = i == currentColor;

                M3.Surface("Bubble Backing", cell, new Vector2(0f, 14f),
                    new Vector2(k_EnvBubbleSize, k_EnvBubbleSize), preset.SwatchColor, M3Theme.k_ShapeFull,
                    raycastTarget: false, style: VisionSurfaceStyle.Glossy, rimStrength: 0.95f, sheenStrength: 1.0f);

                var state = M3.Surface("State Layer", cell, new Vector2(0f, 14f), new Vector2(90f, 90f), Color.clear,
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
                var button = cell.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                button.targetGraphic = hitTarget;
                var capturedColorIndex = i;
                button.onClick.AddListener(() => PickCinemaColorBubble(capturedColorIndex));
                cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

                BuildBubbleLabel(cell, preset.Name);

                var activeDot = M3.Surface("Active", cell, new Vector2(0f, -53f), new Vector2(14f, 4f), M3Theme.Primary,
                    M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure).gameObject;
                activeDot.SetActive(i == currentColor);
            }
        }

        void RefreshEnvironmentSelection()
        {
            var activeIndex = EnvironmentManager.IsIsolated ? EnvironmentManager.CurrentIndex : -1;
            var activeId = EnvironmentManager.IsIsolated ? EnvironmentManager.CurrentId : null;
            for (var i = 0; i < m_EnvBubbles.Count; i++)
            {
                var record = m_EnvBubbles[i];
                bool selected;
                if (!string.IsNullOrEmpty(record.AssetId) && SpatialFolderStore.IsFolderId(record.AssetId))
                {
                    var folder = SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, record.AssetId);
                    selected = !string.IsNullOrEmpty(activeId) && folder != null && folder.ItemIds.Contains(activeId);
                }
                else
                {
                    selected = !string.IsNullOrEmpty(record.AssetId)
                        ? string.Equals(record.AssetId, activeId, StringComparison.Ordinal)
                        : record.EnvIndex == activeIndex;
                }
                if (record.ActiveRing != null)
                    record.ActiveRing.enabled = selected;
                if (record.ActiveDot != null)
                    record.ActiveDot.SetActive(selected);
            }
        }

        public void SetPhonePickerCatalogForTests(IReadOnlyList<PhoneAppPickerEntry> entries)
        {
            m_PhoneCatalog.Clear();
            m_HasTestPhoneCatalog = entries != null;
            if (entries != null)
            {
                for (var i = 0; i < entries.Count; i++)
                    m_PhoneCatalog.Add(entries[i]);
            }
            if (m_PhonePickerShown)
                RebuildPhonePickerGrid();
        }

        public IReadOnlyList<PhoneAppPickerEntry> PhonePickerCatalog => m_PhoneCatalog;

        public void ShowPhonePicker(bool show, bool returnToApps = false)
        {
            if (m_Root == null)
                return;
            if (show)
            {
                var wasRootShown = M3Fade.IsShown(m_Root.gameObject);
                var hadAppsShown = IsShown && m_Grid != null && m_Grid.gameObject.activeSelf;
                var hadEnvShown = m_EnvironmentsShown && m_EnvironmentsGrid != null && m_EnvironmentsGrid.gameObject.activeSelf;

                if (m_ReorderMode)
                    SetReorderMode(false);
                ClearGrab();
                HideAppHeader();
                SyncTrashBar();
                m_FolderRenameKeyboard?.Hide();
                m_EnvironmentsShown = false;
                if (hadEnvShown)
                    DetachOutgoingEphemeral(ref m_EnvironmentsGrid, GridTransitionKind.SwitchView);
                else if (m_EnvironmentsGrid != null)
                    m_EnvironmentsGrid.gameObject.SetActive(false);

                if (hadAppsShown && Application.isPlaying)
                    BeginOutgoingPersistent(m_Grid, GridTransitionKind.SwitchView);
                else if (m_Grid != null)
                    m_Grid.gameObject.SetActive(false);

                if (m_Tagline != null)
                    m_Tagline.gameObject.SetActive(false);
                if (m_TaglinePill != null)
                    m_TaglinePill.gameObject.SetActive(false);
                m_SearchKeyboard?.Hide();
                if (m_AppsButton != null)
                    m_AppsButton.Selected = true;
                if (m_Root.TryGetComponent<Image>(out var rootBg))
                    rootBg.color = m_PortraitMode ? M3Theme.SurfaceContainer : Color.clear;

                if (!m_PhonePickerShown)
                {
                    m_PhonePickerPage = 0;
                    m_PhonePickerShownAt = Time.unscaledTime;
                    m_PhonePickerStatus = "";
                }
                m_PhonePickerShown = true;
                EnsurePhonePickerCatalog();
                m_NextPickerTransition = (hadAppsShown || hadEnvShown)
                    ? GridTransitionKind.SwitchView
                    : (!wasRootShown ? GridTransitionKind.Open : GridTransitionKind.None);
                RebuildPhonePickerGrid();
                if (m_PhonePickerGrid != null)
                    m_PhonePickerGrid.gameObject.SetActive(true);
                M3Fade.SetShown(m_Root.gameObject, true);
                UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
                m_Settings?.RefreshPlacement();
                return;
            }

            if (returnToApps)
            {
                Show(true);
                return;
            }

            var wasShown = m_PhonePickerShown;
            m_PhonePickerShown = false;

            if (wasShown && !m_EnvironmentsShown && (m_Grid == null || !m_Grid.gameObject.activeSelf))
            {
                StartCloseAnimation(m_PhonePickerGrid);
                M3Fade.Hide(m_Root.gameObject, () =>
                {
                    if (!m_PhonePickerShown && m_PhonePickerGrid != null)
                    {
                        RestoreViewTransform(m_PhonePickerGrid);
                        m_PhonePickerGrid.gameObject.SetActive(false);
                    }
                });
            }
            else if (m_PhonePickerGrid != null)
            {
                m_PhonePickerGrid.gameObject.SetActive(false);
            }
        }

        void Update()
        {
            var dt = Time.unscaledDeltaTime;
            StepGridAnimations(dt);
            StepJiggleAndGrab(dt);
            if (!m_PhonePickerShown)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Time.unscaledTime >= m_NextPhonePollAt)
            {
                m_NextPhonePollAt = Time.unscaledTime + k_PhonePickerPollInterval;
                PollPhoneAppHost();
            }
#endif
        }

        void EnsurePhonePickerCatalog()
        {
            if (m_HasTestPhoneCatalog)
                return;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_PhoneAppHost == null)
            {
                try
                {
                    using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                    var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                    if (activity != null)
                        m_PhoneAppHost = new AndroidJavaObject("com.brenpoly.cardboardxr.phoneapps.PhoneAppHost", activity);
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[AppLibrary] Impossibile avviare PhoneAppHost: {e.Message}");
                }
            }
            SyncPhoneCatalogFromHost();
#else
            if (m_PhoneCatalog.Count == 0)
                PopulatePreviewPhoneCatalog();
#endif
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        void PollPhoneAppHost()
        {
            if (m_PhoneAppHost == null)
                return;
            try
            {
                var listVer = m_PhoneAppHost.Call<int>("getAppListVersion");
                if (listVer != m_KnownPhoneListVersion)
                {
                    SyncPhoneCatalogFromHost();
                    RebuildPhonePickerGrid();
                    return;
                }
                var iconsVer = m_PhoneAppHost.Call<int>("getIconsVersion");
                if (iconsVer != m_KnownPhoneIconsVersion)
                {
                    m_KnownPhoneIconsVersion = iconsVer;
                    RefreshPhonePickerIcons();
                }
            }
            catch (Exception) { }
        }

        void SyncPhoneCatalogFromHost()
        {
            if (m_PhoneAppHost == null)
                return;
            try
            {
                m_KnownPhoneListVersion = m_PhoneAppHost.Call<int>("getAppListVersion");
                m_KnownPhoneIconsVersion = m_PhoneAppHost.Call<int>("getIconsVersion");
                var count = m_PhoneAppHost.Call<int>("getAppCount");
                m_PhoneCatalog.Clear();
                for (var i = 0; i < count; i++)
                {
                    var pkg = m_PhoneAppHost.Call<string>("getAppPackage", i) ?? "";
                    var act = m_PhoneAppHost.Call<string>("getAppActivity", i) ?? "";
                    var lbl = m_PhoneAppHost.Call<string>("getAppLabel", i) ?? pkg;
                    var rgb = m_PhoneAppHost.Call<int>("getAppColorRgb", i);
                    var tint = new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
                    m_PhoneCatalog.Add(new PhoneAppPickerEntry
                    {
                        PackageName = pkg,
                        ActivityName = act,
                        Label = lbl,
                        ColorRgb = rgb,
                        Tint = tint,
                        AndroidIndex = i,
                    });
                }
                PrependSystemAppsToPhoneCatalog();
                var pageStart = Mathf.Max(0, m_PhonePickerPage * k_HoneycombPerPage);
                m_PhoneAppHost.Call("prepareIconsAsync", pageStart, k_HoneycombPerPage);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[AppLibrary] Errore lettura lista app telefono: {e.Message}");
            }
        }
#endif

        void PopulatePreviewPhoneCatalog()
        {
            m_PhoneCatalog.Clear();
            var samples = new (string pkg, string lbl, int rgb)[]
            {
                ("com.android.chrome", "Chrome", 0x2563EB),
                ("com.whatsapp", "WhatsApp", 0x059669),
                ("com.instagram.android", "Instagram", 0xDB2777),
                ("com.google.android.youtube", "YouTube", 0xDC2626),
                ("com.spotify.music", "Spotify", 0x16A34A),
                ("org.telegram.messenger", "Telegram", 0x0284C7),
                ("com.google.android.gm", "Gmail", 0xEA580C),
                ("com.google.android.apps.maps", "Maps", 0x0D9488),
                ("com.discord", "Discord", 0x4F46E5),
                ("com.google.android.apps.photos", "Foto", 0xD97706),
                ("com.zhiliaoapp.musically", "TikTok", 0x111827),
                ("com.reddit.frontpage", "Reddit", 0xEA580C),
                ("com.twitter.android", "X", 0x1E293B),
                ("com.android.settings", "Impostazioni", 0x475569),
                ("com.google.android.keep", "Keep", 0xCA8A04),
                ("com.google.android.calendar", "Calendar", 0x2563EB),
            };
            for (var i = 0; i < samples.Length; i++)
            {
                var (pkg, lbl, rgb) = samples[i];
                m_PhoneCatalog.Add(new PhoneAppPickerEntry
                {
                    PackageName = pkg,
                    ActivityName = "",
                    Label = lbl,
                    ColorRgb = rgb,
                    Tint = new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f),
                    AndroidIndex = i,
                });
            }
            PrependSystemAppsToPhoneCatalog();
        }

        void PrependSystemAppsToPhoneCatalog()
        {
            BuildAllAppsCatalog(out var allById, out var defaultAppIds, includeHiddenSystemApps: true);
            if (defaultAppIds.Count == 0)
                return;
            var insertIdx = 0;
            for (var i = 0; i < defaultAppIds.Count; i++)
            {
                var id = defaultAppIds[i];
                if (!IsSystemApp(id) || !allById.TryGetValue(id, out var li))
                    continue;
                m_PhoneCatalog.Insert(insertIdx++, new PhoneAppPickerEntry
                {
                    SystemItemId = id,
                    SystemIcon = li.Icon,
                    Label = li.Title,
                    Tint = li.Tint,
                    AndroidIndex = -1,
                });
            }
        }

        Vector2 CurrentPhonePickerPanelSize()
        {
            var total = Mathf.Max(1, m_PhoneCatalog.Count);
            var paged = HoneycombPages(total) > 1;
            var pageCount = paged ? k_HoneycombPerPage : total;
            var counts = EnvironmentRowCounts(pageCount);
            var maxCols = 1;
            for (var i = 0; i < counts.Length; i++)
                maxCols = Mathf.Max(maxCols, counts[i]);
            var rowCount = Mathf.Max(1, counts.Length);
            var width = maxCols * k_CellWidth + (maxCols - 1) * k_Gap + 2f * k_Padding;
            if (paged)
                width += 2f * (k_ArrowSize + k_Gap);
            width = Mathf.Max(width, k_EnvMinPanelWidth);
            var height = rowCount * k_CellHeight + (rowCount - 1) * k_Gap +
                         k_PhonePickerHeaderHeight + k_EnvFooterHeight + 2f * k_Padding;
            return new Vector2(width, height);
        }

        void RebuildPhonePickerGrid()
        {
            if (m_Root == null)
                return;
            var prevPanelSize = m_Root.sizeDelta;
            var transition = m_NextPickerTransition;
            m_NextPickerTransition = GridTransitionKind.None;

            if (m_PhonePickerGrid != null)
            {
                if (transition != GridTransitionKind.None && m_PhonePickerShown && Application.isPlaying)
                    DetachOutgoingEphemeral(ref m_PhonePickerGrid, transition);
                else
                {
                    DestroySafe(m_PhonePickerGrid.gameObject);
                    m_PhonePickerGrid = null;
                }
            }
            m_PhonePickerPrev = null;
            m_PhonePickerNext = null;
            m_PhonePickerTiles.Clear();

            var total = m_PhoneCatalog.Count;
            m_PhonePickerTotalPages = HoneycombPages(Mathf.Max(1, total));
            m_PhonePickerPage = Mathf.Clamp(m_PhonePickerPage, 0, m_PhonePickerTotalPages - 1);

            var panelSize = CurrentPhonePickerPanelSize();
            m_Root.sizeDelta = panelSize;
            m_PhonePickerGrid = M3.Group("Phone Picker Grid", m_Root, Vector2.zero, panelSize);

            var headerY = panelSize.y * 0.5f - k_PhonePickerHeaderHeight * 0.5f - 4f;
            var header = M3.Group("Phone Picker Header", m_PhonePickerGrid, new Vector2(0f, headerY),
                new Vector2(panelSize.x - 24f, k_PhonePickerHeaderHeight));

            var backWidth = Mathf.Max(136f, M3.ButtonWidth("Indietro", "chevron_left") + 8f);
            var backX = -header.sizeDelta.x * 0.5f + backWidth * 0.5f + 4f;
            var backBtn = M3.Button("Indietro", header, "Indietro", M3Button.Variant.Tonal,
                new Vector2(backX, 0f), () => ShowPhonePicker(false, returnToApps: true), "chevron_left", width: backWidth);
            if (backBtn.Label != null)
            {
                backBtn.Label.textWrappingMode = TextWrappingModes.NoWrap;
                backBtn.Label.overflowMode = TextOverflowModes.Overflow;
            }

            var titlePill = M3.Surface("Picker Title Pill", header, new Vector2(28f, 0f), new Vector2(286f, 38f),
                M3Theme.SurfaceContainer, M3Theme.k_ShapeFull, style: VisionSurfaceStyle.Frosted);
            var titleTxt = M3.Text("Picker Title", titlePill.rectTransform, "Aggiungi app alla Home", M3Theme.Type.TitleMedium,
                Vector2.zero, new Vector2(268f, 30f), M3Theme.OnSurface);
            titleTxt.textWrappingMode = TextWrappingModes.NoWrap;

            var gridCenterY = (k_EnvFooterHeight - k_PhonePickerHeaderHeight) * 0.5f;
            if (total == 0)
            {
                var emptyText = M3.Text("Empty Phone Apps", m_PhonePickerGrid, "Caricamento app del telefono...",
                    M3Theme.Type.BodyLarge, new Vector2(0f, gridCenterY), new Vector2(panelSize.x - 80f, 56f),
                    M3Theme.OnSurface, TextAlignmentOptions.Center);
                BuildPhonePickerFooter(panelSize);
                return;
            }

            var start = m_PhonePickerPage * k_HoneycombPerPage;
            var countOnPage = Mathf.Min(k_HoneycombPerPage, total - start);
#if UNITY_ANDROID && !UNITY_EDITOR
            m_PhoneAppHost?.Call("prepareIconsAsync", start, countOnPage);
#endif
            var counts = EnvironmentRowCounts(countOnPage);
            var rowStep = k_CellHeight + k_Gap;
            var colStep = k_CellWidth + k_Gap;
            var rowStart = 0;
            var rowIndex = 0;
            for (var slot = 0; slot < countOnPage; slot++)
            {
                while (rowIndex < counts.Length && slot >= rowStart + counts[rowIndex])
                {
                    rowStart += counts[rowIndex];
                    rowIndex++;
                }
                var rowCols = counts[rowIndex];
                var col = slot - rowStart;
                var x = (col - (rowCols - 1) * 0.5f) * colStep;
                var y = ((counts.Length - 1) * 0.5f - rowIndex) * rowStep + gridCenterY;
                BuildPhonePickerTile(m_PhoneCatalog[start + slot], new Vector2(x, y));
            }

            if (m_PhonePickerTotalPages > 1)
            {
                var arrowX = panelSize.x * 0.5f - k_Padding - k_ArrowSize * 0.5f;
                m_PhonePickerPrev = M3.IconButton("Previous Phone Apps", m_PhonePickerGrid, "chevron_left",
                    M3Button.Variant.Tonal, new Vector2(-arrowX, gridCenterY), () => TurnPhonePicker(-1));
                m_PhonePickerNext = M3.IconButton("Next Phone Apps", m_PhonePickerGrid, "chevron_right",
                    M3Button.Variant.Tonal, new Vector2(arrowX, gridCenterY), () => TurnPhonePicker(1));
                m_PhonePickerPrev.Interactable = m_PhonePickerPage > 0;
                m_PhonePickerNext.Interactable = m_PhonePickerPage < m_PhonePickerTotalPages - 1;
            }

            BuildPhonePickerFooter(panelSize);
            RefreshPhonePickerIcons();
            RefreshPhonePickerSelection();
            if (m_Root != null && !m_Root.TryGetComponent<AppLibraryScrollTarget>(out _))
                m_Root.gameObject.AddComponent<AppLibraryScrollTarget>().Initialize(this);
            UiRenderQueue.ApplyRecursive(m_Root, UiRenderQueue.k_PalmOverlayQueue);
            if (transition != GridTransitionKind.None && m_PhonePickerShown)
                StartIncomingAnimation(m_PhonePickerGrid, CollectChildCells(m_PhonePickerGrid), transition, prevPanelSize, panelSize);
        }

        void BuildPhonePickerTile(PhoneAppPickerEntry entry, Vector2 pos)
        {
            var cell = M3.Group($"PhoneApp {entry.Label}", m_PhonePickerGrid, pos, new Vector2(k_CellWidth, k_CellHeight));
            var hitTarget = M3.Surface("Hit Target", cell, Vector2.zero, cell.sizeDelta, Color.clear,
                M3Theme.k_ShapeLarge, raycastTarget: true, style: VisionSurfaceStyle.Pure);

            var state = M3.Surface("State Layer", cell, new Vector2(0f, 16f), new Vector2(92f, 92f), Color.clear,
                M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Pure);
            var button = cell.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = hitTarget;
            var captured = entry;
            button.onClick.AddListener(() => OnPhonePickerTileClicked(captured));
            cell.gameObject.AddComponent<M3StateLayer>().Initialize(state, button, Color.white);

            var badgeBg = M3.Surface("Icon Badge", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                entry.Tint, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                rimStrength: 0.95f, sheenStrength: 1.0f);
            TMP_Text badgeInit = null;
            if (entry.IsSystemApp)
            {
                M3.Icon("System Icon", badgeBg.rectTransform,
                    string.IsNullOrEmpty(entry.SystemIcon) ? "apps" : entry.SystemIcon,
                    38f, Vector2.zero, Color.white);
            }
            else
            {
                badgeInit = M3.Text("Initials", badgeBg.rectTransform, ComputePhoneInitials(entry.Label),
                    M3Theme.Type.TitleMedium, Vector2.zero, new Vector2(64f, 64f), Color.white, TextAlignmentOptions.Center);
            }

            var iconBacking = M3.Surface("Icon Backing", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                M3Theme.SurfaceContainerHigh, M3Theme.k_ShapeFull, raycastTarget: false, style: VisionSurfaceStyle.Glossy,
                rimStrength: 0.72f, sheenStrength: 0.85f);
            iconBacking.gameObject.SetActive(false);

            var rawImg = M3.RoundedScreen("App Icon", cell, new Vector2(0f, 16f), new Vector2(k_IconSize, k_IconSize),
                M3Theme.k_ShapeFull, raycastTarget: false, rimStrength: 0.82f, sheenStrength: 0.45f);
            rawImg.gameObject.SetActive(false);

            var starredBadge = M3.Surface("Added Badge", cell, new Vector2(28f, 44f), new Vector2(24f, 24f),
                new Color(0.18f, 0.72f, 0.40f, 0.98f), M3Theme.k_ShapeFull, raycastTarget: false,
                style: VisionSurfaceStyle.Glossy);
            M3.Icon("Check", starredBadge.rectTransform, "check", 15f, Vector2.zero, Color.white);
            starredBadge.gameObject.SetActive(entry.IsSystemApp
                ? !IsSystemAppHidden(entry.SystemItemId)
                : PhoneAppShortcutStore.IsStarred(entry.PackageName));

            var name = M3.TextWithShadow("Name", cell, entry.Label, M3Theme.Type.LabelLarge, new Vector2(0f, -38f),
                new Vector2(k_CellWidth - 8f, 22f), Color.white);
            name.textWrappingMode = TextWrappingModes.NoWrap;

            m_PhonePickerTiles.Add(new PhonePickerTileRecord
            {
                Entry = entry,
                BadgeBg = badgeBg,
                BadgeInitials = badgeInit,
                IconBacking = iconBacking,
                IconImage = rawImg,
                StarredBadge = starredBadge.gameObject,
            });
        }

        void BuildPhonePickerFooter(Vector2 panelSize)
        {
            var footerY = -panelSize.y * 0.5f + k_EnvFooterHeight * 0.5f + 4f;
            var parts = new List<string>(2);
            if (m_PhonePickerTotalPages > 1)
                parts.Add($"Pagina {m_PhonePickerPage + 1} / {m_PhonePickerTotalPages}");
            parts.Add(string.IsNullOrEmpty(m_PhonePickerStatus)
                ? "Tocca un'app per aggiungerla o rimuoverla dalla Home"
                : m_PhonePickerStatus);
            var text = string.Join("  •  ", parts);
            var pillWidth = Mathf.Clamp(panelSize.x - 40f, 280f, 540f);
            var pill = M3.Surface("Phone Picker Footer", m_PhonePickerGrid, new Vector2(0f, footerY),
                new Vector2(pillWidth, 28f), M3Theme.SurfaceContainer, M3Theme.k_ShapeFull,
                style: VisionSurfaceStyle.Frosted);
            m_PhonePickerStatusLabel = M3.Text("Status", pill.rectTransform, text, M3Theme.Type.LabelLarge,
                Vector2.zero, new Vector2(pillWidth - 20f, 22f), M3Theme.OnSurfaceVariant);
            m_PhonePickerStatusLabel.textWrappingMode = TextWrappingModes.NoWrap;
        }

        internal void TurnPhonePicker(int step)
        {
            if (m_PhonePickerTotalPages <= 1)
                return;
            var next = Mathf.Clamp(m_PhonePickerPage + step, 0, m_PhonePickerTotalPages - 1);
            if (next == m_PhonePickerPage)
                return;
            m_PhonePickerPage = next;
            m_NextPickerTransition = GridTransitionKind.PageTurn;
            RebuildPhonePickerGrid();
        }

        void OnPhonePickerTileClicked(PhoneAppPickerEntry entry)
        {
            if (Time.unscaledTime - m_PhonePickerShownAt < k_EnvPickGuardSeconds)
                return;
            TogglePhonePickerApp(entry);
        }

        public bool TogglePhonePickerApp(PhoneAppPickerEntry entry)
        {
            if (entry.IsSystemApp)
            {
                var willAdd = IsSystemAppHidden(entry.SystemItemId);
                SetSystemAppHidden(entry.SystemItemId, !willAdd);
                if (!willAdd)
                {
                    m_SuppressFolderChangeRebuild = true;
                    SpatialFolderStore.RemoveItemFromAllFolders(SpatialFolderScope.Apps, entry.SystemItemId);
                    m_SuppressFolderChangeRebuild = false;
                    m_OrderedIds.Remove(entry.SystemItemId);
                    SaveOrder();
                }
                m_HomeLibraryDirty = true;
                m_PhonePickerStatus = willAdd
                    ? $"{entry.Label} aggiunta alla Home"
                    : $"{entry.Label} rimossa dalla Home";
                RefreshPhonePickerSelection();
                if (m_PhonePickerStatusLabel != null)
                    m_PhonePickerStatusLabel.text = AppLocalization.Translate(m_PhonePickerTotalPages > 1
                        ? $"Pagina {m_PhonePickerPage + 1} / {m_PhonePickerTotalPages}  •  {m_PhonePickerStatus}"
                        : m_PhonePickerStatus);
                return willAdd;
            }
            if (string.IsNullOrEmpty(entry.PackageName))
                return false;
            var tex = TryGetOrLoadPhonePickerIcon(entry);
            m_PhonePickerIconPngs.TryGetValue(entry.PackageName, out var png);
#if UNITY_ANDROID && !UNITY_EDITOR
            if (png == null && m_PhoneAppHost != null)
            {
                try { png = m_PhoneAppHost.Call<byte[]>("getAppIconPng", entry.AndroidIndex); }
                catch (Exception) { }
            }
#endif
            var nowStarred = PhoneAppShortcutStore.ToggleStar(
                entry.PackageName, entry.ActivityName, entry.Label, entry.ColorRgb, tex, png);
            m_PhonePickerStatus = nowStarred
                ? $"{entry.Label} aggiunta alla Home"
                : $"{entry.Label} rimossa dalla Home";
            RefreshPhonePickerSelection();
            if (m_PhonePickerStatusLabel != null)
                m_PhonePickerStatusLabel.text = AppLocalization.Translate(m_PhonePickerTotalPages > 1
                    ? $"Pagina {m_PhonePickerPage + 1} / {m_PhonePickerTotalPages}  •  {m_PhonePickerStatus}"
                    : m_PhonePickerStatus);
            return nowStarred;
        }

        void RefreshPhonePickerSelection()
        {
            for (var i = 0; i < m_PhonePickerTiles.Count; i++)
            {
                var tile = m_PhonePickerTiles[i];
                if (tile.StarredBadge != null)
                    tile.StarredBadge.SetActive(tile.Entry.IsSystemApp
                        ? !IsSystemAppHidden(tile.Entry.SystemItemId)
                        : PhoneAppShortcutStore.IsStarred(tile.Entry.PackageName));
            }
        }

        void RefreshPhonePickerIcons()
        {
            for (var i = 0; i < m_PhonePickerTiles.Count; i++)
            {
                var tile = m_PhonePickerTiles[i];
                var tex = TryGetOrLoadPhonePickerIcon(tile.Entry);
                if (tex != null)
                {
                    tile.BadgeBg.gameObject.SetActive(false);
                    tile.IconBacking.gameObject.SetActive(true);
                    tile.IconImage.texture = tex;
                    tile.IconImage.gameObject.SetActive(true);
                }
                else
                {
                    tile.IconBacking.gameObject.SetActive(false);
                    tile.IconImage.gameObject.SetActive(false);
                    tile.BadgeBg.gameObject.SetActive(true);
                }
            }
        }

        Texture2D TryGetOrLoadPhonePickerIcon(PhoneAppPickerEntry entry)
        {
            if (string.IsNullOrEmpty(entry.PackageName))
                return null;
            if (m_PhonePickerIcons.TryGetValue(entry.PackageName, out var cached) && cached != null)
                return cached;
            var stored = PhoneAppShortcutStore.GetIcon(entry.PackageName);
            if (stored != null)
            {
                m_PhonePickerIcons[entry.PackageName] = stored;
                return stored;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_PhoneAppHost == null)
                return null;
            try
            {
                var bytes = m_PhoneAppHost.Call<byte[]>("getAppIconPngIfCached", entry.AndroidIndex);
                if (bytes != null && bytes.Length > 0)
                {
                    var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false)
                    {
                        filterMode = FilterMode.Bilinear,
                        wrapMode = TextureWrapMode.Clamp,
                    };
                    if (ImageConversion.LoadImage(tex, bytes, markNonReadable: true))
                    {
                        m_PhonePickerIcons[entry.PackageName] = tex;
                        m_PhonePickerIconPngs[entry.PackageName] = bytes;
                        return tex;
                    }
                    Destroy(tex);
                }
            }
            catch (Exception) { }
#endif
            return null;
        }

        static string ComputePhoneInitials(string label)
        {
            if (string.IsNullOrWhiteSpace(label))
                return "AP";
            var parts = label.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
                return (char.ToUpperInvariant(parts[0][0]) + "" + char.ToUpperInvariant(parts[1][0]));
            var s = parts[0];
            return s.Length >= 2 ? s.Substring(0, 2).ToUpperInvariant() : s.ToUpperInvariant();
        }

        // Apple Vision Pro-style motion orchestration for AppLibrary open/close, view switching,
        // and folder zoom-bloom transitions. Snaps deterministically when !Application.isPlaying.
        void StepGridAnimations(float dt)
        {
            if (!Application.isPlaying)
                return;

            if (m_OutgoingActive)
            {
                m_OutgoingElapsed += dt;
                var raw = m_OutgoingDuration > 1e-4f ? Mathf.Clamp01(m_OutgoingElapsed / m_OutgoingDuration) : 1f;
                var eased = VisionMotion.EvaluateExit(raw);
                var alpha = 1f - eased;
                var scale = Mathf.Lerp(1f, m_OutgoingTargetScale, eased);
                var zOffset = Mathf.Lerp(0f, 34f, eased);

                if (m_OutgoingGhost != null)
                {
                    if (m_OutgoingGroup != null)
                        m_OutgoingGroup.alpha = alpha;
                    var rt = m_OutgoingGhost.transform as RectTransform;
                    if (rt != null)
                    {
                        rt.localScale = Vector3.one * scale;
                        var p = rt.localPosition;
                        rt.localPosition = new Vector3(p.x, p.y, zOffset);
                    }
                }
                else if (m_OutgoingPersistent != null)
                {
                    if (m_OutgoingGroup != null)
                        m_OutgoingGroup.alpha = alpha;
                    m_OutgoingPersistent.localScale = Vector3.one * scale;
                    var p = m_OutgoingPersistent.localPosition;
                    m_OutgoingPersistent.localPosition = new Vector3(p.x, p.y, zOffset);
                }

                if (raw >= 1f)
                    CompleteOutgoingImmediately();
            }

            if (m_AnimActive)
            {
                m_AnimElapsed += dt;
                var t = m_AnimDuration > 1e-4f ? Mathf.Clamp01(m_AnimElapsed / m_AnimDuration) : 1f;
                ApplyIncomingFrame(t);
                if (t >= 1f)
                    m_AnimActive = false;
            }

            if (m_ClosingAnimActive)
            {
                m_CloseAnimElapsed += dt;
                var raw = Mathf.Clamp01(m_CloseAnimElapsed / VisionMotion.k_CloseDuration);
                var eased = VisionMotion.EvaluateExit(raw);
                if (m_ClosingView != null)
                {
                    m_ClosingView.localScale = Vector3.one * Mathf.Lerp(1f, 0.90f, eased);
                    var p = m_ClosingView.localPosition;
                    m_ClosingView.localPosition = new Vector3(p.x, p.y, Mathf.Lerp(0f, 32f, eased));
                }
                if (raw >= 1f)
                    m_ClosingAnimActive = false;
            }
        }

        void ApplyIncomingFrame(float overallT)
        {
            var smooth = VisionMotion.EvaluateSmoothOut(overallT);
            if (m_AnimateSize && m_Root != null)
            {
                var curSize = Vector2.LerpUnclamped(m_AnimStartSize, m_AnimTargetSize, smooth);
                m_Root.sizeDelta = curSize;
                if (!m_EnvironmentsShown && !m_PhonePickerShown)
                    PositionAppHeader(curSize);
            }

            if (m_AnimIncomingView != null)
            {
                var startZ = m_AnimKind == GridTransitionKind.FolderClose ? -18f : 30f;
                var viewScale = overallT >= 1f ? 1f : Mathf.Lerp(0.96f, 1f, smooth);
                m_AnimIncomingView.localScale = Vector3.one * viewScale;
                var p = m_AnimIncomingView.localPosition;
                m_AnimIncomingView.localPosition = new Vector3(p.x, p.y, overallT >= 1f ? 0f : Mathf.Lerp(startZ, 0f, smooth));
                if (m_AnimIncomingGroup != null)
                    m_AnimIncomingGroup.alpha = overallT >= 1f ? 1f : Mathf.Clamp01(smooth * 1.35f);
            }

            var invSpan = 1f / Mathf.Max(0.18f, m_AnimDuration - VisionMotion.k_MaxStaggerSeconds);
            for (var i = 0; i < m_AnimBubbles.Count; i++)
            {
                var b = m_AnimBubbles[i];
                if (b.Rect == null)
                    continue;
                if (overallT >= 1f)
                {
                    b.Rect.anchoredPosition = b.ToPos;
                    b.Rect.localScale = Vector3.one;
                    if (b.Group != null)
                        b.Group.alpha = 1f;
                    continue;
                }

                var elapsed = overallT * m_AnimDuration;
                var localT = Mathf.Clamp01((elapsed - b.Delay) * invSpan);
                var spring = VisionMotion.EvaluateSpringOut(localT);
                var smoothLocal = VisionMotion.EvaluateSmoothOut(localT);
                b.Rect.anchoredPosition = Vector2.LerpUnclamped(b.FromPos, b.ToPos, smoothLocal);
                b.Rect.localScale = Vector3.one * Mathf.LerpUnclamped(b.StartScale, 1f, spring);
                if (b.Group != null)
                    b.Group.alpha = Mathf.Clamp01(smoothLocal * 1.45f);
            }
        }

        void StartIncomingAnimation(RectTransform view, IReadOnlyList<RectTransform> bubbles, GridTransitionKind kind,
            Vector2 previousPanelSize, Vector2 targetPanelSize, Vector2? originPos = null)
        {
            if (view == null)
                return;

            m_ClosingAnimActive = false;
            m_ClosingView = null;

            if (!Application.isPlaying || kind == GridTransitionKind.None)
            {
                m_AnimActive = false;
                m_AnimBubbles.Clear();
                if (m_Root != null)
                    m_Root.sizeDelta = targetPanelSize;
                RestoreViewTransform(view);
                if (bubbles != null)
                {
                    for (var i = 0; i < bubbles.Count; i++)
                    {
                        var rt = bubbles[i];
                        if (rt == null)
                            continue;
                        rt.localScale = Vector3.one;
                        if (rt.TryGetComponent<CanvasGroup>(out var cg))
                            cg.alpha = 1f;
                    }
                }
                return;
            }

            if (ReferenceEquals(m_OutgoingPersistent, view))
                CompleteOutgoingImmediately();

            RestoreViewTransform(view);
            m_AnimIncomingView = view;
            m_AnimIncomingGroup = GetOrAddCanvasGroup(view.gameObject);
            m_AnimIncomingGroup.blocksRaycasts = true;
            m_AnimIncomingGroup.interactable = true;

            m_AnimKind = kind;
            m_AnimElapsed = 0f;
            m_AnimDuration = kind switch
            {
                GridTransitionKind.Open => VisionMotion.k_OpenDuration,
                GridTransitionKind.FolderOpen => VisionMotion.k_FolderInDuration,
                GridTransitionKind.FolderClose => VisionMotion.k_SwitchInDuration,
                _ => VisionMotion.k_SwitchInDuration,
            };

            m_AnimStartSize = previousPanelSize.sqrMagnitude > 1f ? previousPanelSize : targetPanelSize;
            m_AnimTargetSize = targetPanelSize;
            m_AnimateSize = (m_AnimStartSize - m_AnimTargetSize).sqrMagnitude > 1f && kind != GridTransitionKind.Open;

            m_AnimBubbles.Clear();
            var maxRadius = 1f;
            if (bubbles != null)
            {
                for (var i = 0; i < bubbles.Count; i++)
                {
                    var rt = bubbles[i];
                    if (rt == null)
                        continue;
                    var dist = originPos.HasValue ? (rt.anchoredPosition - originPos.Value).magnitude : rt.anchoredPosition.magnitude;
                    if (dist > maxRadius)
                        maxRadius = dist;
                }

                var startScale = kind switch
                {
                    GridTransitionKind.FolderOpen => 0.50f,
                    GridTransitionKind.Open => 0.76f,
                    GridTransitionKind.FolderClose => 0.86f,
                    _ => 0.82f,
                };
                var maxStagger = kind == GridTransitionKind.PageTurn ? 0.055f : VisionMotion.k_MaxStaggerSeconds;

                for (var i = 0; i < bubbles.Count; i++)
                {
                    var rt = bubbles[i];
                    if (rt == null)
                        continue;
                    var toPos = rt.anchoredPosition;
                    var distVec = originPos.HasValue ? toPos - originPos.Value : toPos;
                    var fromPos = kind == GridTransitionKind.FolderOpen && originPos.HasValue
                        ? originPos.Value
                        : toPos;
                    m_AnimBubbles.Add(new AnimatedBubble
                    {
                        Rect = rt,
                        Group = GetOrAddCanvasGroup(rt.gameObject),
                        FromPos = fromPos,
                        ToPos = toPos,
                        Delay = VisionMotion.ComputeRadialStagger(distVec, maxRadius, maxStagger),
                        StartScale = startScale,
                    });
                }
            }

            m_AnimActive = true;
            ApplyIncomingFrame(0f);
        }

        void BeginOutgoingPersistent(RectTransform view, GridTransitionKind kind)
        {
            if (!Application.isPlaying || view == null || !view.gameObject.activeSelf)
                return;
            CompleteOutgoingImmediately();
            m_OutgoingPersistent = view;
            m_OutgoingGroup = GetOrAddCanvasGroup(view.gameObject);
            m_OutgoingGroup.blocksRaycasts = false;
            m_OutgoingGroup.interactable = false;
            m_OutgoingGroup.alpha = 1f;
            m_OutgoingElapsed = 0f;
            m_OutgoingDuration = kind == GridTransitionKind.FolderOpen || kind == GridTransitionKind.FolderClose
                ? VisionMotion.k_FolderOutDuration
                : VisionMotion.k_SwitchOutDuration;
            m_OutgoingTargetScale = kind == GridTransitionKind.FolderOpen ? 0.84f : 0.90f;
            m_OutgoingActive = true;
        }

        void DetachOutgoingEphemeral(ref RectTransform oldGrid, GridTransitionKind kind)
        {
            if (oldGrid == null)
                return;
            if (!Application.isPlaying || m_Root == null || !m_Root.gameObject.activeInHierarchy || !oldGrid.gameObject.activeSelf)
            {
                DestroySafe(oldGrid.gameObject);
                oldGrid = null;
                return;
            }
            CompleteOutgoingImmediately();
            m_OutgoingGhost = oldGrid.gameObject;
            oldGrid = null;
            m_OutgoingGhost.transform.SetAsFirstSibling();
            m_OutgoingGroup = GetOrAddCanvasGroup(m_OutgoingGhost);
            m_OutgoingGroup.blocksRaycasts = false;
            m_OutgoingGroup.interactable = false;
            m_OutgoingGroup.alpha = 1f;
            m_OutgoingElapsed = 0f;
            m_OutgoingDuration = kind == GridTransitionKind.FolderOpen || kind == GridTransitionKind.FolderClose
                ? VisionMotion.k_FolderOutDuration
                : VisionMotion.k_SwitchOutDuration;
            m_OutgoingTargetScale = kind == GridTransitionKind.FolderOpen ? 0.84f : 0.90f;
            m_OutgoingActive = true;
        }

        void DetachOutgoingAppSnapshot(GridTransitionKind kind)
        {
            if (!Application.isPlaying || m_Grid == null || m_Root == null || !m_Root.gameObject.activeInHierarchy || !m_Grid.gameObject.activeSelf)
                return;
            CompleteOutgoingImmediately();
            m_OutgoingGhost = Instantiate(m_Grid.gameObject, m_Root, false);
            m_OutgoingGhost.name = "Outgoing Grid Ghost";
            m_OutgoingGhost.transform.SetAsFirstSibling();
            m_OutgoingGroup = GetOrAddCanvasGroup(m_OutgoingGhost);
            m_OutgoingGroup.blocksRaycasts = false;
            m_OutgoingGroup.interactable = false;
            m_OutgoingGroup.alpha = 1f;
            m_OutgoingElapsed = 0f;
            m_OutgoingDuration = kind == GridTransitionKind.FolderOpen || kind == GridTransitionKind.FolderClose
                ? VisionMotion.k_FolderOutDuration
                : VisionMotion.k_SwitchOutDuration;
            m_OutgoingTargetScale = kind == GridTransitionKind.FolderOpen ? 0.84f : 0.90f;
            m_OutgoingActive = true;
        }

        void CompleteOutgoingImmediately()
        {
            m_OutgoingActive = false;
            if (m_OutgoingGhost != null)
            {
                DestroySafe(m_OutgoingGhost);
                m_OutgoingGhost = null;
            }
            if (m_OutgoingPersistent != null)
            {
                RestoreViewTransform(m_OutgoingPersistent);
                if (!ReferenceEquals(m_OutgoingPersistent, m_AnimIncomingView))
                    m_OutgoingPersistent.gameObject.SetActive(false);
                m_OutgoingPersistent = null;
            }
            m_OutgoingGroup = null;
        }

        void StartCloseAnimation(RectTransform activeView)
        {
            CompleteOutgoingImmediately();
            m_AnimActive = false;
            if (!Application.isPlaying || activeView == null)
            {
                m_ClosingAnimActive = false;
                m_ClosingView = null;
                return;
            }
            m_ClosingView = activeView;
            m_CloseAnimElapsed = 0f;
            m_ClosingAnimActive = true;
        }

        static void RestoreViewTransform(RectTransform view)
        {
            if (view == null)
                return;
            view.localScale = Vector3.one;
            var p = view.localPosition;
            view.localPosition = new Vector3(p.x, p.y, 0f);
            if (view.TryGetComponent<CanvasGroup>(out var cg))
            {
                cg.alpha = 1f;
                cg.blocksRaycasts = true;
                cg.interactable = true;
            }
        }

        static CanvasGroup GetOrAddCanvasGroup(GameObject go)
        {
            if (go.TryGetComponent<CanvasGroup>(out var cg))
                return cg;
            return go.AddComponent<CanvasGroup>();
        }

        List<RectTransform> CollectActiveCellsForApps()
        {
            m_IncomingBubbleScratch.Clear();
            for (var i = 0; i < m_Cells.Count; i++)
            {
                var c = m_Cells[i];
                if (c != null && c.activeSelf)
                    m_IncomingBubbleScratch.Add((RectTransform)c.transform);
            }
            return m_IncomingBubbleScratch;
        }

        List<RectTransform> CollectChildCells(RectTransform parent)
        {
            m_IncomingBubbleScratch.Clear();
            if (parent == null)
                return m_IncomingBubbleScratch;
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                var n = child.name;
                if (n.StartsWith("Environment", StringComparison.Ordinal) ||
                    n.StartsWith("Category ", StringComparison.Ordinal) ||
                    n.StartsWith("PolyHaven ", StringComparison.Ordinal) ||
                    n.StartsWith("CinemaColor ", StringComparison.Ordinal) ||
                    n.StartsWith("PhoneApp ", StringComparison.Ordinal))
                {
                    m_IncomingBubbleScratch.Add((RectTransform)child);
                }
            }
            return m_IncomingBubbleScratch;
        }

        Vector2? FindEnvBubblePosition(string childName)
        {
            if (m_EnvironmentsGrid == null || string.IsNullOrEmpty(childName))
                return null;
            var child = m_EnvironmentsGrid.Find(childName) as RectTransform;
            return child != null ? child.anchoredPosition : null;
        }

        // ------------------------------------------------------------------
        // Apple-style Jiggle, Pick-up Drag Reorder, Edge Page Scroll & Trash
        // ------------------------------------------------------------------

        bool IsAppsManageAnyActive =>
            IsShown && (m_ReorderMode || (IsAppFolderOpen && m_AppFolderManageMode && !m_AppFolderPickerMode));

        bool IsEnvManageAnyActive =>
            IsEnvironmentsShown &&
            ((m_EnvMode == EnvPickerMode.MyEnvironments && m_EnvManageMode) ||
             (m_EnvMode == EnvPickerMode.FolderView && m_EnvFolderManageMode));

        void SyncTrashBar()
        {
            var active = IsAppsManageAnyActive || IsEnvManageAnyActive;
            SettingsPanelHub.NotifyTrashBarActive(active);
            if (!active)
                SettingsPanelHub.NotifyTrashHovered(false);
        }

        void OnTrashDropRequested()
        {
            if (m_IsGrabbing)
                DeleteGrabbedItem();
        }

        public void BeginGrabForTests(string itemId, bool isEnvironment) => BeginGrab(itemId, isEnvironment);

        public void SetSimulatedGrabPointerForTests(Vector2? localPos, bool hoverTrash = false)
        {
            m_SimulatedGrabLocalPos = localPos;
            m_SimulatedGrabHoverTrash = hoverTrash;
        }

        public void StepReorderForTests(float dt) => StepJiggleAndGrab(dt);

        public bool CommitGrabForTests()
        {
            if (!m_IsGrabbing)
                return false;
            if (m_GrabHoveredTrash)
                DeleteGrabbedItem();
            else
                DropGrabbedItem();
            return true;
        }

        void BeginGrab(string itemId, bool isEnvironment)
        {
            if (string.IsNullOrEmpty(itemId))
                return;
            ClearGrab();
            if (!isEnvironment)
            {
                if (!CanReorderApp(itemId))
                    return;
                for (var i = 0; i < m_Tiles.Count; i++)
                {
                    var t = m_Tiles[i];
                    if (t.Item.ItemId == itemId && !t.Item.IsFolderPickerItem)
                    {
                        m_IsGrabbing = true;
                        m_GrabIsEnvironment = false;
                        m_GrabbedItemId = itemId;
                        m_GrabbedSourceIndex = t.Index;
                        m_GrabbedTargetIndex = t.Index;
                        m_GrabbedRect = t.Cell;
                        break;
                    }
                }
            }
            else
            {
                for (var i = 0; i < m_EnvBubbles.Count; i++)
                {
                    var b = m_EnvBubbles[i];
                    if (b.AssetId == itemId && b.EditableIndex >= 0)
                    {
                        m_IsGrabbing = true;
                        m_GrabIsEnvironment = true;
                        m_GrabbedItemId = itemId;
                        m_GrabbedSourceIndex = b.EditableIndex;
                        m_GrabbedTargetIndex = b.EditableIndex;
                        m_GrabbedRect = b.Cell;
                        break;
                    }
                }
            }

            if (!m_IsGrabbing)
                return;

            m_EdgeDwellTime = 0f;
            m_EdgeDwellDir = 0;
            m_GrabHoveredTrash = false;
            SettingsPanelHub.NotifyTrashHovered(false);
            if (m_GrabbedRect != null)
            {
                m_GrabbedRect.SetAsLastSibling();
                m_GrabbedRect.localRotation = Quaternion.identity;
                m_GrabbedRect.localScale = Vector3.one * 1.14f;
            }
            if (!isEnvironment)
            {
                RefreshReorderUi();
                UpdateTaglineVisual();
            }
        }

        void ClearGrab()
        {
            if (m_GrabbedRect != null)
            {
                m_GrabbedRect.localScale = Vector3.one;
                m_GrabbedRect.localRotation = Quaternion.identity;
            }
            m_IsGrabbing = false;
            m_GrabIsEnvironment = false;
            m_GrabbedItemId = null;
            m_GrabbedSourceIndex = -1;
            m_GrabbedTargetIndex = -1;
            m_GrabbedRect = null;
            m_EdgeDwellTime = 0f;
            m_EdgeDwellDir = 0;
            m_GrabHoveredTrash = false;
            SettingsPanelHub.NotifyTrashHovered(false);
        }

        public void DropGrabbedItem()
        {
            if (!m_IsGrabbing)
                return;
            var isEnv = m_GrabIsEnvironment;
            var from = m_GrabbedSourceIndex;
            var to = m_GrabbedTargetIndex;
            ClearGrab();

            if (!isEnv)
            {
                if (IsAppFolderOpen && !m_AppFolderPickerMode)
                {
                    m_SuppressFolderChangeRebuild = true;
                    SpatialFolderStore.MoveItemToIndex(SpatialFolderScope.Apps, m_OpenAppFolderId, from, to);
                    m_SuppressFolderChangeRebuild = false;
                }
                else if (MoveItemToIndex(m_OrderedIds, from, to))
                {
                    SaveOrder();
                }
                RebuildLibrary(preservePage: true);
                return;
            }

            if (m_EnvMode == EnvPickerMode.FolderView)
            {
                m_SuppressFolderChangeRebuild = true;
                SpatialFolderStore.MoveItemToIndex(SpatialFolderScope.Environments, m_OpenEnvFolderId, from, to);
                m_SuppressFolderChangeRebuild = false;
            }
            else if (MoveItemToIndex(m_EnvRootOrderedIds, from, to))
            {
                SaveEnvOrder();
            }
            RebuildEnvironmentsGrid();
        }

        public void DeleteGrabbedItem()
        {
            if (!m_IsGrabbing)
                return;
            var isEnv = m_GrabIsEnvironment;
            var itemId = m_GrabbedItemId;
            ClearGrab();

            if (!isEnv)
            {
                RemoveAppFromHome(itemId);
                return;
            }

            if (m_EnvMode == EnvPickerMode.FolderView)
            {
                m_SuppressFolderChangeRebuild = true;
                SpatialFolderStore.RemoveItemFromFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId, itemId);
                m_SuppressFolderChangeRebuild = false;
                RebuildEnvironmentsGrid();
            }
            else if (SpatialFolderStore.IsFolderId(itemId))
            {
                DeleteEnvFolder(itemId);
            }
            else
            {
                RemoveSavedEnvironment(itemId);
            }
        }

        GazePointer ResolveGazePointer()
        {
            if (m_GazePointer != null)
                return m_GazePointer;
            m_GazePointer = FindAnyObjectByType<GazePointer>();
            return m_GazePointer;
        }

        bool TryGetGrabLocalPoint(out Vector2 localPoint, out bool hoverTrash)
        {
            localPoint = Vector2.zero;
            hoverTrash = false;
            if (m_SimulatedGrabLocalPos.HasValue)
            {
                localPoint = m_SimulatedGrabLocalPos.Value;
                hoverTrash = m_SimulatedGrabHoverTrash || IsPointInFallbackTrashZone(localPoint);
                return true;
            }

            var gaze = ResolveGazePointer();
            if (gaze == null || m_Root == null)
                return false;

            var ray = gaze.PointerRay;
            var rootPlane = new Plane(m_Root.forward, m_Root.position);
            if (rootPlane.Raycast(ray, out var enter) && enter > 0.05f && enter < 10f)
            {
                var hitLocal = m_Root.InverseTransformPoint(ray.GetPoint(enter));
                localPoint = new Vector2(hitLocal.x, hitLocal.y);
            }
            else if (m_GrabbedRect != null)
            {
                localPoint = m_GrabbedRect.anchoredPosition;
            }

            var trashRect = SettingsSummoner.ActiveTrashBarRect;
            if (trashRect != null)
            {
                if (gaze.Target != null && gaze.Target.transform.IsChildOf(trashRect))
                {
                    hoverTrash = true;
                }
                else
                {
                    var trashPlane = new Plane(trashRect.forward, trashRect.position);
                    if (trashPlane.Raycast(ray, out var tEnter) && tEnter > 0.05f && tEnter < 10f)
                    {
                        var tLocal = trashRect.InverseTransformPoint(ray.GetPoint(tEnter));
                        var r = trashRect.rect;
                        if (tLocal.x >= r.xMin - 24f && tLocal.x <= r.xMax + 24f &&
                            tLocal.y >= r.yMin - 24f && tLocal.y <= r.yMax + 24f)
                        {
                            hoverTrash = true;
                        }
                    }
                }
            }

            if (!hoverTrash)
                hoverTrash = IsPointInFallbackTrashZone(localPoint);
            return true;
        }

        bool IsPointInFallbackTrashZone(Vector2 localPos) =>
            m_Root != null &&
            localPos.y < -m_Root.sizeDelta.y * 0.5f - 28f &&
            Mathf.Abs(localPos.x) <= 150f;

        bool CanGrabTurnPage(int dir)
        {
            if (dir == 0)
                return false;
            if (!m_GrabIsEnvironment)
                return m_Pages > 1 && (dir < 0 ? m_Page > 0 : m_Page < m_Pages - 1);
            return m_EnvTotalPages > 1 && (dir < 0 ? CurrentEnvPage > 0 : CurrentEnvPage < m_EnvTotalPages - 1);
        }

        void ExecuteGrabEdgePageTurn(int dir, Vector2 cursorLocalPos)
        {
            var itemId = m_GrabbedItemId;
            var fromIdx = m_GrabbedSourceIndex;
            var isEnv = m_GrabIsEnvironment;

            if (!isEnv)
            {
                var nextPage = Mathf.Clamp(m_Page + dir, 0, m_Pages - 1);
                if (nextPage == m_Page)
                    return;
                var perPage = CurrentPerPage();
                var list = (IsAppFolderOpen && !m_AppFolderPickerMode)
                    ? SpatialFolderStore.GetFolder(SpatialFolderScope.Apps, m_OpenAppFolderId)?.ItemIds
                    : m_OrderedIds;
                if (list == null || list.Count == 0)
                    return;
                var destIdx = dir > 0
                    ? Mathf.Clamp(nextPage * perPage, 0, list.Count - 1)
                    : Mathf.Clamp((nextPage + 1) * perPage - 1, 0, list.Count - 1);
                if (IsAppFolderOpen && !m_AppFolderPickerMode)
                {
                    m_SuppressFolderChangeRebuild = true;
                    SpatialFolderStore.MoveItemToIndex(SpatialFolderScope.Apps, m_OpenAppFolderId, fromIdx, destIdx);
                    m_SuppressFolderChangeRebuild = false;
                }
                else
                {
                    MoveItemToIndex(m_OrderedIds, fromIdx, destIdx);
                    SaveOrder();
                }
                m_Page = nextPage;
                RebuildLibrary(preservePage: true);
                ShowPage(nextPage);
                BeginGrab(itemId, isEnvironment: false);
                if (m_GrabbedRect != null)
                    m_GrabbedRect.anchoredPosition = cursorLocalPos;
                return;
            }

            var totalEnvPages = m_EnvTotalPages;
            var curEnvPage = CurrentEnvPage;
            var nextEnvPage = Mathf.Clamp(curEnvPage + dir, 0, totalEnvPages - 1);
            if (nextEnvPage == curEnvPage)
                return;
            var envPerPage = m_EnvMode == EnvPickerMode.FolderView ? k_HoneycombPerPage : k_EnvBrowsePerPage;
            var envList = m_EnvMode == EnvPickerMode.FolderView
                ? SpatialFolderStore.GetFolder(SpatialFolderScope.Environments, m_OpenEnvFolderId)?.ItemIds
                : m_EnvRootOrderedIds;
            if (envList == null || envList.Count == 0)
                return;
            var envDestIdx = dir > 0
                ? Mathf.Clamp(nextEnvPage * envPerPage, 0, envList.Count - 1)
                : Mathf.Clamp((nextEnvPage + 1) * envPerPage - 1, 0, envList.Count - 1);
            if (m_EnvMode == EnvPickerMode.FolderView)
            {
                m_SuppressFolderChangeRebuild = true;
                SpatialFolderStore.MoveItemToIndex(SpatialFolderScope.Environments, m_OpenEnvFolderId, fromIdx, envDestIdx);
                m_SuppressFolderChangeRebuild = false;
                m_EnvFolderPage = nextEnvPage;
            }
            else
            {
                MoveItemToIndex(m_EnvRootOrderedIds, fromIdx, envDestIdx);
                SaveEnvOrder();
                m_EnvMyPage = nextEnvPage;
            }
            m_NextEnvTransition = GridTransitionKind.PageTurn;
            RebuildEnvironmentsGrid();
            BeginGrab(itemId, isEnvironment: true);
            if (m_GrabbedRect != null)
                m_GrabbedRect.anchoredPosition = cursorLocalPos;
        }

        void StepJiggleAndGrab(float dt)
        {
            var appsEditing = IsAppsManageAnyActive;
            var envEditing = IsEnvManageAnyActive;
            if (!appsEditing && !envEditing)
            {
                if (m_IsGrabbing)
                    ClearGrab();
                return;
            }

            m_JigglePhaseTime += Mathf.Max(0f, dt);
            var blend = dt > 0f ? (1f - Mathf.Exp(-dt * 18f)) : 1f;
            var grabBlend = dt > 0f ? (1f - Mathf.Exp(-dt * 24f)) : 1f;

            if (m_IsGrabbing && m_GrabIsEnvironment != envEditing)
                ClearGrab();

            if (m_IsGrabbing && TryGetGrabLocalPoint(out var localPt, out var hoverTrash))
            {
                m_GrabHoveredTrash = hoverTrash;
                SettingsPanelHub.NotifyTrashHovered(hoverTrash);

                if (m_GrabbedRect != null)
                {
                    m_GrabbedRect.anchoredPosition = Vector2.Lerp(m_GrabbedRect.anchoredPosition, localPt, grabBlend);
                    m_GrabbedRect.localRotation = Quaternion.identity;
                    m_GrabbedRect.localScale = Vector3.one * (hoverTrash ? 0.86f : 1.14f);
                }

                if (!hoverTrash && m_Root != null)
                {
                    var halfW = m_Root.sizeDelta.x * 0.5f;
                    var dir = localPt.x <= -halfW + k_GrabEdgeMarginDp
                        ? -1
                        : (localPt.x >= halfW - k_GrabEdgeMarginDp ? 1 : 0);
                    if (dir != 0 && CanGrabTurnPage(dir))
                    {
                        if (dir == m_EdgeDwellDir)
                            m_EdgeDwellTime += dt;
                        else
                        {
                            m_EdgeDwellDir = dir;
                            m_EdgeDwellTime = dt;
                        }
                        if (m_EdgeDwellTime >= k_GrabEdgeDwellSeconds)
                        {
                            m_EdgeDwellTime = 0f;
                            ExecuteGrabEdgePageTurn(dir, localPt);
                            return;
                        }
                    }
                    else
                    {
                        m_EdgeDwellDir = 0;
                        m_EdgeDwellTime = 0f;
                    }

                    UpdateGrabTargetSlot(localPt);
                }
                else
                {
                    m_EdgeDwellDir = 0;
                    m_EdgeDwellTime = 0f;
                }
            }

            if (appsEditing)
            {
                var perPage = CurrentPerPage();
                for (var i = 0; i < m_Tiles.Count; i++)
                {
                    var tile = m_Tiles[i];
                    if (tile.Cell == null)
                        continue;
                    var reorderable = CanReorderApp(tile.Item.ItemId) && !tile.Item.IsFolderPickerItem;
                    if (!reorderable)
                        continue;
                    if (m_IsGrabbing && tile.Item.ItemId == m_GrabbedItemId)
                        continue;

                    var targetPos = tile.SlotPos;
                    if (m_IsGrabbing && !m_GrabIsEnvironment && tile.Index / perPage == m_Page)
                    {
                        var visualSlot = ShiftSlotIndex(tile.Index, m_GrabbedSourceIndex, m_GrabbedTargetIndex);
                        if (visualSlot >= 0 && visualSlot < m_Tiles.Count)
                            targetPos = m_Tiles[visualSlot].SlotPos;
                    }
                    tile.Cell.anchoredPosition = Vector2.Lerp(tile.Cell.anchoredPosition, targetPos, blend);
                    tile.Cell.localRotation = Quaternion.Euler(0f, 0f,
                        Mathf.Sin(m_JigglePhaseTime * 16.5f + i * 1.37f) * 2.6f);
                }
            }

            if (envEditing)
            {
                for (var i = 0; i < m_EnvBubbles.Count; i++)
                {
                    var b = m_EnvBubbles[i];
                    if (b.Cell == null || b.EditableIndex < 0)
                        continue;
                    if (m_IsGrabbing && b.AssetId == m_GrabbedItemId)
                        continue;

                    var targetPos = b.SlotPos;
                    if (m_IsGrabbing && m_GrabIsEnvironment)
                    {
                        var visualSlot = ShiftSlotIndex(b.EditableIndex, m_GrabbedSourceIndex, m_GrabbedTargetIndex);
                        for (var k = 0; k < m_EnvBubbles.Count; k++)
                        {
                            if (m_EnvBubbles[k].EditableIndex == visualSlot)
                            {
                                targetPos = m_EnvBubbles[k].SlotPos;
                                break;
                            }
                        }
                    }
                    b.Cell.anchoredPosition = Vector2.Lerp(b.Cell.anchoredPosition, targetPos, blend);
                    b.Cell.localRotation = Quaternion.Euler(0f, 0f,
                        Mathf.Sin(m_JigglePhaseTime * 16.5f + i * 1.49f) * 2.6f);
                }
            }
        }

        static int ShiftSlotIndex(int index, int sourceIndex, int targetIndex)
        {
            if (sourceIndex == targetIndex)
                return index;
            if (index < sourceIndex && index >= targetIndex)
                return index + 1;
            if (index > sourceIndex && index <= targetIndex)
                return index - 1;
            return index;
        }

        void UpdateGrabTargetSlot(Vector2 localPt)
        {
            if (!m_GrabIsEnvironment)
            {
                var perPage = CurrentPerPage();
                var bestDist = float.PositiveInfinity;
                var bestIdx = m_GrabbedTargetIndex;
                for (var i = 0; i < m_Tiles.Count; i++)
                {
                    var t = m_Tiles[i];
                    if (!CanReorderApp(t.Item.ItemId) || t.Item.IsFolderPickerItem)
                        continue;
                    if (t.Index / perPage != m_Page)
                        continue;
                    var d = (localPt - t.SlotPos).sqrMagnitude;
                    if (d < bestDist)
                    {
                        bestDist = d;
                        bestIdx = t.Index;
                    }
                }
                m_GrabbedTargetIndex = bestIdx;
                return;
            }

            var bestEnvDist = float.PositiveInfinity;
            var bestEnvIdx = m_GrabbedTargetIndex;
            for (var i = 0; i < m_EnvBubbles.Count; i++)
            {
                var b = m_EnvBubbles[i];
                if (b.EditableIndex < 0)
                    continue;
                var d = (localPt - b.SlotPos).sqrMagnitude;
                if (d < bestEnvDist)
                {
                    bestEnvDist = d;
                    bestEnvIdx = b.EditableIndex;
                }
            }
            m_GrabbedTargetIndex = bestEnvIdx;
        }
    }

    sealed class AppLibraryScrollTarget : MonoBehaviour, IVisualScrollTarget
    {
        AppLibrary m_Library;
        RectTransform m_Rect;
        float m_Accum;
        float m_LastTurnAt = float.NegativeInfinity;

        public RectTransform ScrollRectTransform => m_Rect;

        public void Initialize(AppLibrary library)
        {
            m_Library = library;
            m_Rect = GetComponent<RectTransform>();
        }

        public bool CanVisualScroll =>
            m_Library != null && m_Rect != null &&
            ((m_Library.IsShown && m_Library.PageCount > 1) ||
             m_Library.CanScrollEnvironments ||
             m_Library.CanScrollPhonePicker);

        public void OnVisualTouchBegin(Vector2 localPoint) => m_Accum = 0f;

        public void OnVisualTouchMove(Vector2 localPoint, Vector2 localDelta)
        {
            if (!CanVisualScroll)
                return;
            var primary = Mathf.Abs(localDelta.x) >= Mathf.Abs(localDelta.y) ? localDelta.x : -localDelta.y;
            m_Accum += primary;
            if (Mathf.Abs(m_Accum) < 65f)
                return;
            if (Time.unscaledTime - m_LastTurnAt < 0.28f)
            {
                m_Accum = 0f;
                return;
            }
            m_LastTurnAt = Time.unscaledTime;
            var step = m_Accum < 0f ? 1 : -1;
            if (m_Library.CanScrollPhonePicker)
                m_Library.TurnPhonePicker(step);
            else if (m_Library.CanScrollEnvironments)
                m_Library.TurnEnvironments(step);
            else
                m_Library.Turn(step);
            m_Accum = 0f;
        }

        public void OnVisualTouchEnd(Vector2 localPoint, bool cancelled) => m_Accum = 0f;
    }
}
