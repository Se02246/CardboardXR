using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using TMPro;
using CardboardXR.Hands;
using CardboardXR.UI;
using UnityEngine;
using UnityEngine.Video;

namespace CardboardXR.Demos.Video
{
    // Watch 360 and VR180 videos, 2D or 3D. It opens on a library of what's on the phone (see
    // VideoLibrary); pick one and it plays around you. Pinch (or tap the screen) anywhere on the
    // video to bring up the controls, a little below where you're looking: play and pause, jump back
    // or ahead 10 s, seek by clicking the bar, the next video, the format (when a file's name doesn't
    // say it), and the library (the lobby is on the settings panel). Pinch on the video again to
    // put them away. They stay where they appeared rather than following the head, so they can be
    // looked at.
    // The demo runs in 3DoF with the AR session and hand tracking off; PinchInput's light pinch
    // detector runs, slowing down with no hand in view, leaving most of the heat to the video
    // decoder. Logs [Video].
    [RequireComponent(typeof(VideoPlayer))]
    public class VideoDemo : Demo
    {
        // The controls appear this far below where the head looks, in degrees, so they don't cover
        // what was being watched, but no lower than k_LowestPitch.
        const float k_ControlsBelowGaze = 20f;
        const float k_LowestPitch = -60f;
        const float k_PanelDistance = 1.5f;
        const float k_SkipSeconds = 10f;
        const int k_EntriesPerPage = 5;
        const float k_StatusSeconds = 5f;

        [SerializeField] VideoSphere m_Sphere;
        // The repository's placeholders. Any other videos in StreamingAssets (Tools/make_videos.sh copies
        // your own in for local builds) come first.
        [Tooltip("Videos in StreamingAssets, offered first, so there's something to watch without copying any.")]
        [SerializeField] string[] m_Bundled = { "Sample_360.mp4", "Sample_180_sbs.mp4" };

        CoreServices m_Core;
        VideoPlayer m_Player;
        RenderTexture m_Texture;
        List<VideoEntry> m_Library = new();
        int m_Current = -1;
        int m_Wanted = -1;
        Coroutine m_Download;
        int m_Dropped;
        float m_NextStatus;

        struct PhoneVideoCandidate
        {
            public long Id;
            public string Name;
            public long DurationMs;
            public int Width;
            public int Height;
            public string LocalPath;
        }

        RectTransform m_Panel;
        RectTransform m_LibraryPage;
        RectTransform m_ControlsPage;
        RectTransform m_ImportPage;
        RectTransform m_ImportPermGroup;
        TMP_Text m_Title;
        TMP_Text m_FormatLine;
        TMP_Text m_Time;
        M3Button m_Play;
        M3Slider m_Seek;
        TMP_Text m_PageLabel;
        M3Button m_PreviousPage;
        M3Button m_NextPage;
        TMP_Text m_EmptyMessage;
        TMP_Text m_ImportStatus;
        TMP_Text m_ImportEmptyMessage;
        TMP_Text m_ImportPageLabel;
        M3Button m_ImportPrevPage;
        M3Button m_ImportNextPage;
        readonly List<(M3Button item, TMP_Text supporting)> m_EntryButtons = new();
        readonly List<(M3Button item, TMP_Text supporting)> m_ImportButtons = new();
        readonly List<PhoneVideoCandidate> m_PhoneVideos = new();
        int m_Page;
        int m_ImportPageIndex;
        int m_KnownPhoneListVersion = -1;
        int m_KnownPhoneImportVersion = -1;
        bool m_ImportWasInFlight;
        bool m_ShowingLibrary;
        bool m_ShowingImport;
        bool m_ControlsShown;
#if UNITY_ANDROID && !UNITY_EDITOR
        AndroidJavaObject m_VideoBridge;
#endif

        public override void OnDemoEnter(CoreServices core)
        {
            m_Core = core;
            m_Player = GetComponent<VideoPlayer>();
            m_Player.playOnAwake = false;
            m_Player.source = VideoSource.Url;
            m_Player.renderMode = VideoRenderMode.RenderTexture;
            m_Player.isLooping = true;
            m_Player.skipOnDrop = true;
            m_Player.audioOutputMode = VideoAudioOutputMode.Direct;
            m_Player.prepareCompleted += OnPrepared;
            m_Player.errorReceived += OnError;
            m_Player.frameDropped += OnFrameDropped;
            m_Sphere.Clicked += OnVideoClicked;

            BuildPanel();
            Refresh();
            ShowLibrary();
        }

        public override void OnDemoExit(CoreServices core)
        {
            if (m_Download != null)
                StopCoroutine(m_Download);
            m_Player.prepareCompleted -= OnPrepared;
            m_Player.errorReceived -= OnError;
            m_Player.frameDropped -= OnFrameDropped;
            m_Sphere.Clicked -= OnVideoClicked;
            m_Player.Stop();
            m_Sphere.Show(null, default);
            ReleaseTexture();
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_VideoBridge != null)
            {
                try
                {
                    m_VideoBridge.Call("shutdown");
                    m_VideoBridge.Dispose();
                }
                catch (Exception) { }
                m_VideoBridge = null;
            }
#endif
        }

        void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && m_ShowingImport)
                RefreshPhoneVideos();
        }

        void OnDestroy() => ReleaseTexture();

        void Update()
        {
            if (m_Core == null)
                return;
            if (m_ShowingLibrary)
                UpdateLibraryLabels();
            else if (m_ShowingImport)
                PollPhoneVideoBridge();
            else if (m_ControlsShown)
                UpdateControls();

            if (m_Current >= 0 && m_Player.isPrepared && Time.unscaledTime >= m_NextStatus)
            {
                m_NextStatus = Time.unscaledTime + k_StatusSeconds;
                Debug.Log($"[Video] {(m_Player.isPlaying ? "Playing" : "Paused")} at {Clock(m_Player.time)} of {Clock(m_Player.length)}, " +
                          $"{m_Dropped} frames dropped in the last {k_StatusSeconds:F0} s");
                m_Dropped = 0;
            }
        }

        void Refresh()
        {
            m_Library = VideoLibrary.Find(m_Bundled, out var bundled);
            m_Page = 0;
            Debug.Log($"[Video] {m_Library.Count} videos: {bundled} bundled, the rest from {VideoLibrary.VideoFolder}");
        }

        // Plays an entry, downloading it first if it's a Drive video not yet in the cache.
        void Play(int index)
        {
            if (index < 0 || index >= m_Library.Count)
                return;
            var entry = m_Library[index];
            m_Wanted = index;
            if (entry.NeedsDownload)
            {
                if (m_Download == null)
                    m_Download = StartCoroutine(DownloadThenPlay(entry, index));
                return;
            }

            m_Player.Stop();
            m_Sphere.Show(null, default);
            m_Current = index;
            m_Player.url = entry.Url;
            m_Player.Prepare();
            m_Title.text = entry.Title;
            entry.Status = "Loading";
            Debug.Log($"[Video] Opening {entry.Title} ({entry.Format})");
        }

        IEnumerator DownloadThenPlay(VideoEntry entry, int index)
        {
            yield return DriveDownloader.Download(entry, null);
            m_Download = null;
            // Only if it's still the one wanted: something else may have been picked meanwhile.
            if (entry.Url != null && m_Wanted == index)
                Play(index);
        }

        void OnPrepared(VideoPlayer player)
        {
            var entry = m_Library[m_Current];
            var width = (int)player.width;
            var height = (int)player.height;
            if (m_Texture == null || m_Texture.width != width || m_Texture.height != height)
            {
                ReleaseTexture();
                m_Texture = new RenderTexture(width, height, 0) { name = "Video" };
            }
            player.targetTexture = m_Texture;
            m_Sphere.Show(m_Texture, entry.Format);
            player.Play();
            entry.Status = null;
            m_Dropped = 0;
            m_NextStatus = Time.unscaledTime + k_StatusSeconds;
            Debug.Log($"[Video] Playing {entry.Title}: {width}x{height} at {player.frameRate:F0} fps, {Clock(player.length)}, " +
                      $"{entry.Format}, {player.audioTrackCount} audio tracks");
            HidePanel();
        }

        void OnError(VideoPlayer player, string message)
        {
            if (m_Current >= 0)
                m_Library[m_Current].Status = $"Couldn't play: {message}";
            Debug.LogWarning($"[Video] Couldn't play {(m_Current >= 0 ? m_Library[m_Current].Title : player.url)}: {message}");
            m_Current = -1;
            m_Sphere.Show(null, default);
            ShowLibrary();
        }

        void OnFrameDropped(VideoPlayer player) => m_Dropped++;

        void TogglePlay()
        {
            if (m_Current < 0 || !m_Player.isPrepared)
                return;
            if (m_Player.isPlaying)
                m_Player.Pause();
            else
                m_Player.Play();
            Debug.Log($"[Video] {(m_Player.isPlaying ? "Resumed" : "Paused")} at {Clock(m_Player.time)}");
        }

        void Skip(float seconds) => SeekTo(m_Player.time + seconds);

        void SeekTo(double seconds)
        {
            if (m_Current < 0 || !m_Player.isPrepared || !m_Player.canSetTime)
                return;
            // The player moves there a moment later, so log the target: reading its time back here
            // still gives where it was.
            var target = System.Math.Clamp(seconds, 0.0, System.Math.Max(0.0, m_Player.length - 0.5));
            Debug.Log($"[Video] Seek from {Clock(m_Player.time)} to {Clock(target)}");
            m_Player.time = target;
        }

        void Next()
        {
            if (m_Library.Count > 0)
                Play((Mathf.Max(m_Current, 0) + 1) % m_Library.Count);
        }

        void CycleFormat()
        {
            if (m_Current < 0)
                return;
            var entry = m_Library[m_Current];
            entry.Format = entry.Format.Next();
            if (m_Player.isPrepared)
                m_Sphere.Show(m_Texture, entry.Format);
            Debug.Log($"[Video] Format of {entry.Title} set to {entry.Format}");
        }

        void ReleaseTexture()
        {
            if (m_Texture == null)
                return;
            if (m_Player != null && m_Player.targetTexture == m_Texture)
                m_Player.targetTexture = null;
            m_Texture.Release();
            Destroy(m_Texture);
            m_Texture = null;
        }

        public override void OnDemoRefocus(CoreServices core)
        {
            if (core != null)
                m_Core = core;
            if (m_Panel != null && CardboardXR.Stereo.SpatialWindowAnchor.IsStowed(m_Panel))
                CardboardXR.Stereo.SpatialWindowAnchor.SetFloatingStowed(false);
            if (m_ControlsShown)
                ShowControls();
            else if (m_ShowingImport)
                ShowImportPage();
            else
                ShowLibrary();
        }

        // Where the head is looking, in degrees above (+) or below (-) the horizon.
        float HeadPitch => Mathf.Asin(Mathf.Clamp(m_Core.Head.forward.y, -1f, 1f)) * Mathf.Rad2Deg;

        // A tap on the video toggles the controls. It also closes the library, back to the video.
        void OnVideoClicked()
        {
            if (m_ShowingLibrary || m_ShowingImport || m_ControlsShown)
                HidePanel();
            else
                ShowControls();
        }

        void ShowLibrary()
        {
            m_ShowingLibrary = true;
            m_ShowingImport = false;
            m_ControlsShown = false;
            m_LibraryPage.gameObject.SetActive(true);
            m_ControlsPage.gameObject.SetActive(false);
            if (m_ImportPage != null)
                m_ImportPage.gameObject.SetActive(false);
            PlacePanel(-12f, k_LibrarySize);
            UpdateLibraryLabels();
        }

        void ShowImportPage()
        {
            m_ShowingLibrary = false;
            m_ShowingImport = true;
            m_ControlsShown = false;
            m_ImportPageIndex = 0;
            m_LibraryPage.gameObject.SetActive(false);
            m_ControlsPage.gameObject.SetActive(false);
            if (m_ImportPage != null)
                m_ImportPage.gameObject.SetActive(true);
            PlacePanel(-12f, k_LibrarySize);
            RefreshPhoneVideos();
        }

        void ShowControls()
        {
            m_ShowingLibrary = false;
            m_ShowingImport = false;
            m_ControlsShown = true;
            m_LibraryPage.gameObject.SetActive(false);
            if (m_ImportPage != null)
                m_ImportPage.gameObject.SetActive(false);
            m_ControlsPage.gameObject.SetActive(true);
            PlacePanel(Mathf.Max(HeadPitch - k_ControlsBelowGaze, k_LowestPitch), k_ControlsSize);
            UpdateControls();
        }

        void HidePanel()
        {
            m_ShowingLibrary = false;
            m_ShowingImport = false;
            m_ControlsShown = false;
            M3Fade.Hide(m_Panel.gameObject);
        }

        // In front of where the head faces, at a pitch, turned to face it. It stays there until it's
        // hidden and shown again.
        void PlacePanel(float pitch, Vector2 size)
        {
            WorldUi.PlaceInFront(m_Panel, m_Core.Head, k_PanelDistance, pitch);
            m_Panel.sizeDelta = size;
            M3Fade.Show(m_Panel.gameObject);
        }

        void UpdateControls()
        {
            var ready = m_Current >= 0 && m_Player.isPrepared;
            if (m_Current >= 0)
            {
                var entry = m_Library[m_Current];
                m_Title.text = entry.Title;
                m_FormatLine.text = entry.Status ?? entry.Format.ToString();
            }
            m_Play.Icon = ready && m_Player.isPlaying ? "pause" : "play_arrow";
            m_Time.text = ready ? $"{Clock(m_Player.time)} / {Clock(m_Player.length)}" : "";
            m_Seek.Value = ready && m_Player.length > 0 ? (float)(m_Player.time / m_Player.length) : 0f;
        }

        void UpdateLibraryLabels()
        {
            var pages = Mathf.Max(1, (m_Library.Count + k_EntriesPerPage - 1) / k_EntriesPerPage);
            m_Page = Mathf.Clamp(m_Page, 0, pages - 1);
            m_PageLabel.text = $"{m_Page + 1} of {pages}";
            m_PreviousPage.Interactable = m_Page > 0;
            m_NextPage.Interactable = m_Page < pages - 1;
            m_EmptyMessage.gameObject.SetActive(m_Library.Count == 0);
            for (var i = 0; i < m_EntryButtons.Count; i++)
            {
                var index = m_Page * k_EntriesPerPage + i;
                var (item, supporting) = m_EntryButtons[i];
                item.gameObject.SetActive(index < m_Library.Count);
                if (index >= m_Library.Count)
                    continue;
                var entry = m_Library[index];
                item.Text = entry.Title;
                item.Icon = entry.NeedsDownload ? "cloud_download" : "movie";
                supporting.text = entry.Status ?? (entry.NeedsDownload ? "Google Drive: pinch to download" : entry.Format.ToString());
                if (item.Selected != (index == m_Current))
                    item.Selected = index == m_Current;
            }
        }

        // Both pages share one Material panel, k_PanelDistance away, sized to the page showing. Sizes in dp.
        static readonly Vector2 k_LibrarySize = new(600f, 536f);
        static readonly Vector2 k_ControlsSize = new(600f, 352f);

        void BuildPanel()
        {
            m_Panel = WorldUi.Panel("Video Panel", transform, k_LibrarySize, k_PanelDistance);

            // The library: a list of videos, a page at a time.
            m_LibraryPage = WorldUi.CreateGroup("Library", m_Panel);
            m_LibraryPage.gameObject.AddComponent<VideoLibraryScrollTarget>().Initialize(this);
            M3.Text("Header", m_LibraryPage, "Video 360°", M3Theme.Type.TitleLarge, new Vector2(-140f, 220f), new Vector2(240f, 32f),
                alignment: TextAlignmentOptions.Left);
            M3.Button("Upload Video", m_LibraryPage, "Carica Video", M3Button.Variant.Filled, new Vector2(102f, 220f),
                ShowImportPage, "add", 196f);
            M3.IconButton("Refresh", m_LibraryPage, "refresh", M3Button.Variant.Text, new Vector2(248f, 220f), () =>
            {
                Refresh();
                UpdateLibraryLabels();
            });
            for (var i = 0; i < k_EntriesPerPage; i++)
            {
                var slot = i;
                m_EntryButtons.Add(M3.ListItem($"Entry {i}", m_LibraryPage, "movie", new Vector2(0f, 152f - i * 68f), 552f,
                    () => Play(m_Page * k_EntriesPerPage + slot)));
            }
            var folder = Application.platform == RuntimePlatform.IPhonePlayer
                ? "Su Mac apri iPhone nel Finder > File > CardboardXR > Videos per trascinare i video."
                : $"Usa \"Carica Video\" qui sopra oppure copia in:\n{VideoLibrary.VideoFolder}";
            m_EmptyMessage = M3.Text("Empty", m_LibraryPage, "Nessun video disponibile.\n\n" + folder +
                "\n\nTag nel nome file: _360, _180, _sbs, _tb. Puoi cambiare formato anche dai controlli.",
                M3Theme.Type.BodyMedium, new Vector2(0f, 16f), new Vector2(520f, 300f), M3Theme.OnSurfaceVariant);
            m_PreviousPage = M3.IconButton("Previous page", m_LibraryPage, "chevron_left", M3Button.Variant.Text, new Vector2(-84f, -212f),
                () => Page(-1));
            m_PageLabel = M3.Text("Page", m_LibraryPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, -212f), new Vector2(100f, 24f),
                M3Theme.OnSurfaceVariant);
            m_NextPage = M3.IconButton("Next page", m_LibraryPage, "chevron_right", M3Button.Variant.Text, new Vector2(84f, -212f),
                () => Page(1));

            // Import page: pick 360 / 180 / standard videos from phone gallery and load directly into CardboardXR.
            m_ImportPage = WorldUi.CreateGroup("Import Phone Video", m_Panel);
            m_ImportPage.gameObject.AddComponent<VideoImportScrollTarget>().Initialize(this);
            M3.IconButton("Import Back", m_ImportPage, "chevron_left", M3Button.Variant.Text,
                new Vector2(-248f, 220f), ShowLibrary);
            M3.Text("Import Header", m_ImportPage, "Carica Video dal Telefono", M3Theme.Type.TitleLarge,
                new Vector2(-8f, 220f), new Vector2(400f, 32f), alignment: TextAlignmentOptions.Left);
            M3.IconButton("Import Refresh", m_ImportPage, "refresh", M3Button.Variant.Text,
                new Vector2(248f, 220f), RefreshPhoneVideos);
            m_ImportStatus = M3.Text("Import Status", m_ImportPage, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, 186f), new Vector2(544f, 22f), M3Theme.Primary);
            for (var i = 0; i < k_EntriesPerPage; i++)
            {
                var slot = i;
                m_ImportButtons.Add(M3.ListItem($"Phone Video {i}", m_ImportPage, "movie",
                    new Vector2(0f, 140f - i * 64f), 552f, () => OnPhoneVideoClicked(m_ImportPageIndex * k_EntriesPerPage + slot)));
            }
            m_ImportEmptyMessage = M3.Text("Import Empty", m_ImportPage,
                "Nessun video trovato sul telefono.\nTocca Aggiorna dopo aver salvato un video 360°.",
                M3Theme.Type.BodyMedium, new Vector2(0f, 10f), new Vector2(500f, 180f), M3Theme.OnSurfaceVariant);
            m_ImportPermGroup = WorldUi.CreateGroup("Import Permission", m_ImportPage);
            M3.Text("Import Perm Text", m_ImportPermGroup,
                "Consenti l'accesso ai video del telefono per caricare e guardare i tuoi video 360° o VR180.",
                M3Theme.Type.BodyMedium, new Vector2(0f, 26f), new Vector2(480f, 78f), M3Theme.OnSurfaceVariant);
            M3.Button("Import Perm Allow", m_ImportPermGroup, "Consenti Accesso Video", M3Button.Variant.Filled,
                new Vector2(0f, -50f), RequestVideoPermission, "verified_user", 276f);
            m_ImportPrevPage = M3.IconButton("Import Prev", m_ImportPage, "chevron_left", M3Button.Variant.Text,
                new Vector2(-84f, -212f), () => PageImport(-1));
            m_ImportPageLabel = M3.Text("Import Page Label", m_ImportPage, "", M3Theme.Type.BodyMedium,
                new Vector2(0f, -212f), new Vector2(100f, 24f), M3Theme.OnSurfaceVariant);
            m_ImportNextPage = M3.IconButton("Import Next", m_ImportPage, "chevron_right", M3Button.Variant.Text,
                new Vector2(84f, -212f), () => PageImport(1));
            m_ImportPage.gameObject.SetActive(false);

            // The controls: what's playing, a seek slider, transport, then the rest.
            m_ControlsPage = WorldUi.CreateGroup("Controls", m_Panel);
            m_Title = M3.Text("Title", m_ControlsPage, "", M3Theme.Type.TitleMedium, new Vector2(0f, 140f), new Vector2(552f, 24f));
            m_Title.textWrappingMode = TextWrappingModes.NoWrap;
            m_FormatLine = M3.Text("Format", m_ControlsPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, 116f), new Vector2(552f, 20f),
                M3Theme.OnSurfaceVariant);
            m_Seek = M3.Slider("Seek", m_ControlsPage, new Vector2(0f, 76f), 552f);
            m_Seek.Clicked += fraction =>
            {
                if (m_Current >= 0 && m_Player.isPrepared)
                    SeekTo(fraction * m_Player.length);
            };
            m_Time = M3.Text("Time", m_ControlsPage, "", M3Theme.Type.BodyMedium, new Vector2(0f, 46f), new Vector2(552f, 20f),
                M3Theme.OnSurfaceVariant);

            M3.IconButton("Back 10 s", m_ControlsPage, "replay_10", M3Button.Variant.Tonal, new Vector2(-100f, -20f),
                () => Skip(-k_SkipSeconds));
            m_Play = M3.IconButton("Play", m_ControlsPage, "play_arrow", M3Button.Variant.Filled, new Vector2(0f, -20f), TogglePlay, 80f);
            M3.IconButton("Ahead 10 s", m_ControlsPage, "forward_10", M3Button.Variant.Tonal, new Vector2(100f, -20f),
                () => Skip(k_SkipSeconds));

            const float width = 168f;
            M3.Button("Library", m_ControlsPage, "Library", M3Button.Variant.Tonal, new Vector2(-176f, -128f), ShowLibrary, "video_library",
                width);
            M3.Button("Next video", m_ControlsPage, "Next", M3Button.Variant.Tonal, new Vector2(0f, -128f), Next, "skip_next", width);
            M3.Button("Format", m_ControlsPage, "Format", M3Button.Variant.Tonal, new Vector2(176f, -128f), CycleFormat, "aspect_ratio",
                width);
        }

        internal int LibraryCount => m_Library.Count;
        internal int PageCount => Mathf.Max(1, (m_Library.Count + k_EntriesPerPage - 1) / k_EntriesPerPage);
        internal bool IsShowingLibrary => m_ShowingLibrary;
        internal bool IsShowingImport => m_ShowingImport;
        internal int ImportPageCount => Mathf.Max(1, (m_PhoneVideos.Count + k_EntriesPerPage - 1) / k_EntriesPerPage);

        internal void Page(int step)
        {
            m_Page += step;
            UpdateLibraryLabels();
        }

        internal void PageImport(int step)
        {
            m_ImportPageIndex += step;
            UpdateImportLabels();
        }

        void EnsureVideoBridge()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_VideoBridge != null)
                return;
            try
            {
                using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
                if (activity != null)
                    m_VideoBridge = new AndroidJavaObject("com.brenpoly.cardboardxr.video.VideoGalleryBridge", activity);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Video] Could not initialize VideoGalleryBridge: {e.Message}");
            }
#endif
        }

        bool HasVideoPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureVideoBridge();
            if (m_VideoBridge == null)
                return false;
            try { return m_VideoBridge.Call<bool>("hasPermission"); }
            catch (Exception) { return false; }
#else
            return true;
#endif
        }

        void RequestVideoPermission()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureVideoBridge();
            try { m_VideoBridge?.Call("requestPermission"); }
            catch (Exception) { }
#endif
        }

        void RefreshPhoneVideos()
        {
            m_ImportPageIndex = 0;
            if (!HasVideoPermission())
            {
                m_PhoneVideos.Clear();
                UpdateImportLabels();
                return;
            }
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureVideoBridge();
            try { m_VideoBridge?.Call("refreshAsync"); }
            catch (Exception) { }
            SyncPhoneVideosFromBridge();
#else
            m_PhoneVideos.Clear();
            try
            {
                var myVideos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
                if (!string.IsNullOrEmpty(myVideos) && Directory.Exists(myVideos))
                {
                    foreach (var path in Directory.GetFiles(myVideos))
                    {
                        var ext = Path.GetExtension(path).ToLowerInvariant();
                        if (ext is not (".mp4" or ".mov" or ".m4v" or ".webm"))
                            continue;
                        m_PhoneVideos.Add(new PhoneVideoCandidate
                        {
                            Id = m_PhoneVideos.Count + 1,
                            Name = Path.GetFileName(path),
                            LocalPath = path,
                        });
                    }
                }
            }
            catch (Exception) { }
#endif
            UpdateImportLabels();
        }

        void PollPhoneVideoBridge()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureVideoBridge();
            if (m_VideoBridge == null)
            {
                UpdateImportLabels();
                return;
            }
            try
            {
                var listVer = m_VideoBridge.Call<int>("getListVersion");
                if (listVer != m_KnownPhoneListVersion)
                {
                    m_KnownPhoneListVersion = listVer;
                    SyncPhoneVideosFromBridge();
                }

                var importing = m_VideoBridge.Call<bool>("isImporting");
                var importVer = m_VideoBridge.Call<int>("getImportVersion");
                if (importing)
                    m_ImportWasInFlight = true;

                if (importVer != m_KnownPhoneImportVersion)
                {
                    m_KnownPhoneImportVersion = importVer;
                    var importedPath = m_VideoBridge.Call<string>("getLastImportedPath");
                    var error = m_VideoBridge.Call<string>("getLastError");
                    if (m_ImportWasInFlight && !importing)
                    {
                        m_ImportWasInFlight = false;
                        if (!string.IsNullOrEmpty(importedPath) && File.Exists(importedPath))
                        {
                            PlayImportedPath(importedPath);
                            return;
                        }
                        if (!string.IsNullOrEmpty(error) && m_ImportStatus != null)
                            m_ImportStatus.text = $"Errore: {error}";
                    }
                }
            }
            catch (Exception) { }
#endif
            UpdateImportLabels();
        }

        void SyncPhoneVideosFromBridge()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            m_PhoneVideos.Clear();
            if (m_VideoBridge == null)
                return;
            try
            {
                var count = m_VideoBridge.Call<int>("getVideoCount");
                for (var i = 0; i < count; i++)
                {
                    m_PhoneVideos.Add(new PhoneVideoCandidate
                    {
                        Id = m_VideoBridge.Call<long>("getVideoId", i),
                        Name = m_VideoBridge.Call<string>("getVideoName", i) ?? $"Video_{i}.mp4",
                        DurationMs = m_VideoBridge.Call<long>("getVideoDurationMs", i),
                        Width = m_VideoBridge.Call<int>("getVideoWidth", i),
                        Height = m_VideoBridge.Call<int>("getVideoHeight", i),
                    });
                }
            }
            catch (Exception) { }
#endif
        }

        void UpdateImportLabels()
        {
            var hasPerm = HasVideoPermission();
            if (m_ImportPermGroup != null)
                m_ImportPermGroup.gameObject.SetActive(!hasPerm);

            var importing = false;
            var pct = 0;
            var refreshing = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            if (m_VideoBridge != null)
            {
                try
                {
                    importing = m_VideoBridge.Call<bool>("isImporting");
                    pct = m_VideoBridge.Call<int>("getImportProgress");
                    refreshing = m_VideoBridge.Call<bool>("isRefreshing");
                }
                catch (Exception) { }
            }
#endif
            if (m_ImportStatus != null)
            {
                if (importing)
                    m_ImportStatus.text = AppLocalization.Translate($"Caricamento video in corso… {pct}%");
                else if (refreshing)
                    m_ImportStatus.text = AppLocalization.Translate("Ricerca video sul telefono…");
                else if (hasPerm && m_PhoneVideos.Count > 0 && !m_ImportStatus.text.StartsWith("Errore:") && !m_ImportStatus.text.StartsWith("Error:"))
                    m_ImportStatus.text = AppLocalization.Translate("Seleziona un video dal telefono per caricarlo e riprodurlo in 360°.");
                else if (!hasPerm)
                    m_ImportStatus.text = "";
            }

            var pages = ImportPageCount;
            m_ImportPageIndex = Mathf.Clamp(m_ImportPageIndex, 0, pages - 1);
            if (m_ImportPageLabel != null)
                m_ImportPageLabel.text = AppLocalization.Translate($"{m_ImportPageIndex + 1} di {pages}");
            if (m_ImportPrevPage != null)
                m_ImportPrevPage.Interactable = hasPerm && !importing && m_ImportPageIndex > 0;
            if (m_ImportNextPage != null)
                m_ImportNextPage.Interactable = hasPerm && !importing && m_ImportPageIndex < pages - 1;
            if (m_ImportEmptyMessage != null)
                m_ImportEmptyMessage.gameObject.SetActive(hasPerm && !refreshing && m_PhoneVideos.Count == 0);

            for (var i = 0; i < m_ImportButtons.Count; i++)
            {
                var idx = m_ImportPageIndex * k_EntriesPerPage + i;
                var (item, supporting) = m_ImportButtons[i];
                var visible = hasPerm && idx < m_PhoneVideos.Count;
                item.gameObject.SetActive(visible);
                if (!visible)
                    continue;
                var v = m_PhoneVideos[idx];
                item.Text = Path.GetFileNameWithoutExtension(v.Name);
                item.Icon = "360";
                item.Interactable = !importing;
                supporting.text = VideoLibrary.FormatPhoneVideoMeta(v.DurationMs, v.Width, v.Height, v.Name);
            }
        }

        void OnPhoneVideoClicked(int index)
        {
            if (index < 0 || index >= m_PhoneVideos.Count)
                return;
            var candidate = m_PhoneVideos[index];
#if UNITY_ANDROID && !UNITY_EDITOR
            EnsureVideoBridge();
            if (m_VideoBridge == null)
                return;
            Directory.CreateDirectory(VideoLibrary.VideoFolder);
            m_ImportWasInFlight = true;
            m_VideoBridge.Call("importVideoAsync", candidate.Id, VideoLibrary.VideoFolder);
            if (m_ImportStatus != null)
                m_ImportStatus.text = AppLocalization.Translate($"Caricamento di {candidate.Name}…");
#else
            if (!string.IsNullOrEmpty(candidate.LocalPath) && File.Exists(candidate.LocalPath))
            {
                Directory.CreateDirectory(VideoLibrary.VideoFolder);
                var safeName = VideoLibrary.SanitizeImportedFileName(candidate.Name);
                var dest = Path.Combine(VideoLibrary.VideoFolder, safeName);
                File.Copy(candidate.LocalPath, dest, overwrite: true);
                PlayImportedPath(dest);
            }
#endif
        }

        void PlayImportedPath(string importedPath)
        {
            Refresh();
            var idx = m_Library.FindIndex(e => string.Equals(e.Url, importedPath, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                var fileName = Path.GetFileName(importedPath);
                m_Library.Add(new VideoEntry
                {
                    Title = Path.GetFileNameWithoutExtension(fileName),
                    Format = VideoFormat.FromFileName(fileName),
                    Url = importedPath,
                });
                idx = m_Library.Count - 1;
            }
            m_ShowingImport = false;
            ShowLibrary();
            Play(idx);
        }

        static string Clock(double seconds)
        {
            var total = (int)System.Math.Max(0.0, seconds);
            return total >= 3600 ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}" : $"{total / 60}:{total % 60:00}";
        }
    }

    sealed class VideoImportScrollTarget : MonoBehaviour, IVisualScrollTarget
    {
        VideoDemo m_Demo;
        RectTransform m_Rect;
        float m_Accum;
        float m_LastTurnAt = float.NegativeInfinity;

        public RectTransform ScrollRectTransform => m_Rect;

        public void Initialize(VideoDemo demo)
        {
            m_Demo = demo;
            m_Rect = GetComponent<RectTransform>();
        }

        public bool CanVisualScroll => m_Demo != null && m_Demo.IsShowingImport && m_Demo.ImportPageCount > 1 && m_Rect != null;

        public void OnVisualTouchBegin(Vector2 localPoint) => m_Accum = 0f;

        public void OnVisualTouchMove(Vector2 localPoint, Vector2 localDelta)
        {
            if (!CanVisualScroll)
                return;
            var primary = Mathf.Abs(localDelta.y) >= Mathf.Abs(localDelta.x) ? localDelta.y : -localDelta.x;
            m_Accum += primary;
            if (Mathf.Abs(m_Accum) < 65f)
                return;
            if (Time.unscaledTime - m_LastTurnAt < 0.28f)
            {
                m_Accum = 0f;
                return;
            }
            m_LastTurnAt = Time.unscaledTime;
            m_Demo.PageImport(m_Accum > 0f ? 1 : -1);
            m_Accum = 0f;
        }

        public void OnVisualTouchEnd(Vector2 localPoint, bool cancelled) => m_Accum = 0f;
    }

    sealed class VideoLibraryScrollTarget : MonoBehaviour, IVisualScrollTarget
    {
        VideoDemo m_Demo;
        RectTransform m_Rect;
        float m_Accum;
        float m_LastTurnAt = float.NegativeInfinity;

        public RectTransform ScrollRectTransform => m_Rect;

        public void Initialize(VideoDemo demo)
        {
            m_Demo = demo;
            m_Rect = GetComponent<RectTransform>();
        }

        public bool CanVisualScroll => m_Demo != null && m_Demo.IsShowingLibrary && m_Demo.PageCount > 1 && m_Rect != null;

        public void OnVisualTouchBegin(Vector2 localPoint) => m_Accum = 0f;

        public void OnVisualTouchMove(Vector2 localPoint, Vector2 localDelta)
        {
            if (!CanVisualScroll)
                return;
            var primary = Mathf.Abs(localDelta.y) >= Mathf.Abs(localDelta.x) ? localDelta.y : -localDelta.x;
            m_Accum += primary;
            if (Mathf.Abs(m_Accum) < 65f)
                return;
            if (Time.unscaledTime - m_LastTurnAt < 0.28f)
            {
                m_Accum = 0f;
                return;
            }
            m_LastTurnAt = Time.unscaledTime;
            m_Demo.Page(m_Accum > 0f ? 1 : -1);
            m_Accum = 0f;
        }

        public void OnVisualTouchEnd(Vector2 localPoint, bool cancelled) => m_Accum = 0f;
    }
}
