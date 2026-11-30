using System.Collections.Generic;

namespace CardboardXR.UI
{
    // The Material Icons (Round) the app uses, by name, with their codepoints from the font's
    // codepoints file. The icon font asset is made with exactly these glyphs (MaterialAssets).
    public static class M3Icons
    {
        public static readonly IReadOnlyDictionary<string, int> Codepoints = new Dictionary<string, int>
        {
            ["home"] = 0xe88a,
            ["my_location"] = 0xe55c,
            ["view_in_ar"] = 0xe9fe,
            ["visibility"] = 0xe8f4,
            ["radar"] = 0xf04e,
            ["pinch"] = 0xeb38,
            ["qr_code_scanner"] = 0xf206,
            ["smartphone"] = 0xe32c,
            ["tablet"] = 0xe32f,
            ["view_agenda"] = 0xe8e9,
            ["replay_10"] = 0xe059,
            ["forward_10"] = 0xe056,
            ["play_arrow"] = 0xe037,
            ["pause"] = 0xe034,
            ["skip_next"] = 0xe044,
            ["movie"] = 0xe02c,
            ["cloud_download"] = 0xe2c0,
            ["undo"] = 0xe166,
            ["delete"] = 0xe872,
            ["brush"] = 0xe3ae,
            ["close"] = 0xe5cd,
            ["refresh"] = 0xe5d5,
            ["door_front"] = 0xeffd,
            ["video_library"] = 0xe04a,
            ["aspect_ratio"] = 0xe85b,
            ["check"] = 0xe5ca,
            ["replay"] = 0xe042,
            ["360"] = 0xe577,
            ["touch_app"] = 0xe913,
            ["auto_awesome"] = 0xe65f,
            ["palette"] = 0xe40a,
            ["edit"] = 0xe3c9,
            ["circle"] = 0xef4a,
            ["line_weight"] = 0xe91a,
            ["emoji_events"] = 0xea23,
            ["stop"] = 0xe047,
            ["timer"] = 0xe425,
            ["settings"] = 0xe8b8,
            ["chevron_left"] = 0xe5cb,
            ["chevron_right"] = 0xe5cc,
            ["open_with"] = 0xe89f,
            ["restart_alt"] = 0xf053,
            ["flag"] = 0xe153,
            ["front_hand"] = 0xe769,
            ["apps"] = 0xe5c3,
            ["bolt"] = 0xea0b,
            ["keyboard"] = 0xe312,
            ["mic"] = 0xe029,
            ["cast"] = 0xe307,
            ["volume_up"] = 0xe050,
            ["volume_off"] = 0xe04f,
            ["add"] = 0xe145,
            ["push_pin"] = 0xf10d,
            ["visibility_off"] = 0xe8f5,
            ["open_in_new"] = 0xe89e,
            ["flashlight_on"] = 0xf00a,
            ["flashlight_off"] = 0xf009,
            ["landscape"] = 0xe3f7,
            ["star"] = 0xe838,
            ["star_border"] = 0xe83a,
            ["swap_horiz"] = 0xe8d4,
            ["skip_previous"] = 0xe045,
            ["music_note"] = 0xe405,
            ["notifications"] = 0xe7f4,
            ["notifications_active"] = 0xe7f7,
            ["schedule"] = 0xe8b5,
            ["search"] = 0xe8b6,
            ["photo_library"] = 0xe413,
            ["verified_user"] = 0xe8e8,
            ["tune"] = 0xe429,
            ["wifi"] = 0xe63e,
            ["bluetooth"] = 0xe1a7,
            ["do_not_disturb_on"] = 0xe644,
            ["dark_mode"] = 0xe51c,
            ["brightness_6"] = 0xe3ab,
            ["battery_std"] = 0xe1a5,
            ["battery_charging_full"] = 0xe1a3,
        };

        // The icon's character, for a TMP text set in the icon font; empty for an unknown name.
        public static string Glyph(string name) =>
            name != null && Codepoints.TryGetValue(name, out var codepoint) ? char.ConvertFromUtf32(codepoint) : "";

        // Every icon's character, for building the font asset.
        public static string AllGlyphs()
        {
            var text = new System.Text.StringBuilder();
            foreach (var codepoint in Codepoints.Values)
                text.Append(char.ConvertFromUtf32(codepoint));
            return text.ToString();
        }
    }
}
