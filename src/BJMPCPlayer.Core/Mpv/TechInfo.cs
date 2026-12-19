using System.Globalization;

namespace BJMPCPlayer.Core.Mpv;

public sealed record TechLine(string Section, string Label, string Value, bool Highlight = false);

/// <summary>Informations techniques en direct (façon « Informations sur le codec » de VLC).</summary>
public static class TechInfo
{
    public static IReadOnlyList<TechLine> Collect(MpvPlayer p)
    {
        var l = new List<TechLine>();
        string? S(string n) => p.GetString(n);
        void Add(string sec, string label, string? value, bool hi = false) { if (!string.IsNullOrWhiteSpace(value)) l.Add(new(sec, label, value!, hi)); }

        // ---- Audio
        var ao = S("current-ao");
        bool exclusiveWanted = S("audio-exclusive") == "yes";
        Add("Audio", "Sortie", ao switch
        {
            "wasapi" => "WASAPI (Windows Audio Session API)",
            null or "" => "aucune (rien en lecture)",
            _ => ao,
        }, ao == "wasapi");
        if (ao == "wasapi")
            Add("Audio", "Mode", exclusiveWanted ? "Exclusif demandé"
                                                 : "Partagé — passe par le mélangeur de Windows", true);
        Add("Audio", "Périphérique", DeviceName(p, S("audio-device")));
        Add("Audio", "Codec", Join(S("audio-codec"), Kbps(p.GetDouble("audio-bitrate"))));
        Add("Audio", "Format du fichier", AudioFormat(p, "audio-params"));
        Add("Audio", "Envoyé à la carte son", AudioFormat(p, "audio-out-params"), true);
        var fmt = S("audio-out-params/format");
        if (!string.IsNullOrEmpty(fmt))
            Add("Audio", "Transport indiqué par mpv", fmt.StartsWith("spdif", StringComparison.OrdinalIgnoreCase)
                ? "Flux compressé direct — vérifier le format sur l’ampli"
                : "PCM — pas de bitstream compressé", true);
        if (!string.IsNullOrWhiteSpace(S("audio-spdif")))
            Add("Audio", "Transmission demandée", S("audio-spdif"));
        Add("Audio", "Volume logiciel", $"{p.Volume:0.##} % · vitesse {p.Speed:0.##}×");
        if (fmt != null && !fmt.StartsWith("spdif", StringComparison.OrdinalIgnoreCase))
        {
            var observations = new List<string>();
            foreach (var (prop, label) in new[] { ("samplerate", "fréquence"), ("channels", "canaux"), ("format", "format numérique") })
            {
                var before = S("audio-params/" + prop);
                var after = S("audio-out-params/" + prop);
                if (before == null || after == null) observations.Add(label + " non vérifié");
                else if (before != after) observations.Add($"{label} {before} → {after}");
            }
            if (Math.Abs(p.Volume - 100) > 0.001) observations.Add("gain logiciel non neutre");
            if (Math.Abs(p.Speed - 1) > 0.001) observations.Add("vitesse modifiée");
            if (!exclusiveWanted) observations.Add("mode partagé");
            if (!string.IsNullOrEmpty(S("af"))) observations.Add("filtre audio");
            Add("Audio", "Écarts PCM", observations.Count == 0 ? "Aucun écart déclaré par mpv. Matériel non vérifié." : string.Join(" · ", observations), true);
        }
        var af = S("af");
        Add("Audio", "Traitements", string.IsNullOrEmpty(af) ? "aucun filtre utilisateur" : af.Contains("dynaudnorm") ? "égalisation du volume" : af);

        // ---- Vidéo
        if (p.HasVideo())
        {
            Add("Vidéo", "Rendu", S("current-vo"));
            var hw = S("hwdec-current");
            Add("Vidéo", "Décodage", string.IsNullOrEmpty(hw) || hw == "no" ? "logiciel (processeur)" : $"matériel — {hw} (carte graphique)", true);
            Add("Vidéo", "Codec", Join(S("video-codec"), Kbps(p.GetDouble("video-bitrate"))));
            var w = p.GetLong("video-params/w"); var h = p.GetLong("video-params/h");
            Add("Vidéo", "Image", w > 0 ? Join($"{w}×{h}", S("video-params/pixelformat"), S("video-params/primaries"), S("video-params/gamma")) : null);
            string Signal(string? gamma) => gamma switch
            {
                "pq" or "smpte2084" => "HDR PQ",
                "hlg" or "arib-std-b67" => "HDR HLG",
                null or "" or "unknown" => "non communiqué",
                _ => gamma
            };
            Add("Vidéo", "Signal source", Signal(S("video-params/gamma")));
            Add("Vidéo", "Cible du rendu mpv", Join(Signal(S("video-target-params/gamma")), S("video-target-params/primaries")));
            var sw = p.GetLong("osd-dimensions/w");
            var sh = p.GetLong("osd-dimensions/h");
            if (sw > 0 && sh > 0) Add("Vidéo", "Surface de rendu", $"{sw}×{sh} pixels");
            var fps = p.GetDouble("container-fps");
            Add("Vidéo", "Images/s", fps > 0 ? fps.Value.ToString("0.###", CultureInfo.InvariantCulture) : null);
            var dropped = (p.GetLong("frame-drop-count") ?? 0) + (p.GetLong("decoder-frame-drop-count") ?? 0);
            Add("Vidéo", "Images perdues", dropped.ToString(CultureInfo.InvariantCulture));
        }

        // ---- Fichier
        Add("Fichier", "Conteneur", S("file-format"));
        var size = p.GetLong("file-size");
        Add("Fichier", "Taille", size > 0 ? $"{size / 1048576.0:0.0} Mo" : null);
        Add("Fichier", "Moteur", Join(S("mpv-version"), "FFmpeg " + S("ffmpeg-version")));
        return l;
    }

    private static string? AudioFormat(MpvPlayer p, string prop)
    {
        var rate = p.GetLong(prop + "/samplerate");
        if (rate is null or 0) return null;
        var fmt = p.GetString(prop + "/format");
        var ch = p.GetLong(prop + "/channel-count") ?? 0;
        var layout = p.GetString(prop + "/hr-channels") ?? p.GetString(prop + "/channels");
        return Join($"{rate / 1000.0:0.#} kHz".Replace('.', ','), SampleFormat(fmt), ch > 0 ? $"{ch} {(ch == 1 ? "canal" : "canaux")} ({layout})" : layout);
    }

    /// <summary>« s16 » → « 16 bits entiers », « floatp » → « 32 bits flottants »…</summary>
    public static string? SampleFormat(string? f) => f switch
    {
        null or "" => null,
        "u8" or "u8p" => "8 bits",
        "s16" or "s16p" => "16 bits entiers",
        "s24" or "s24p" => "24 bits entiers",
        "s32" or "s32p" => "32 bits entiers",
        "float" or "floatp" => "32 bits flottants",
        "double" or "doublep" => "64 bits flottants",
        _ when f.StartsWith("spdif") => "bitstream numérique (" + f + ")",
        _ => f,
    };

    private static string? DeviceName(MpvPlayer p, string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        if (id == "auto") return "automatique (sortie par défaut de Windows)";
        return p.AudioDevices().FirstOrDefault(d => d.Name == id)?.Description ?? id;
    }

    private static string? Kbps(double? bps) => bps > 0 ? $"{bps / 1000:0} kbit/s" : null;
    private static string Join(params string?[] parts) => string.Join(" · ", parts.Where(x => !string.IsNullOrWhiteSpace(x)));
}
