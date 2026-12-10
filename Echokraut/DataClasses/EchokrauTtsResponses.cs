using System.Collections.Generic;

namespace Echokraut.DataClasses
{
    /// <summary>Response of EchokrauTTS <c>GET /samples</c> — the available voice sample filenames
    /// (with extension, e.g. <c>Female_Hyur_Iceheart.wav</c>).</summary>
    public class EchokrauTtsSamplesResponse
    {
        public List<string> samples { get; set; } = new();
    }

    /// <summary>Response of EchokrauTTS <c>GET /health</c>.</summary>
    public class EchokrauTtsHealthResponse
    {
        public string? status { get; set; }
        public string? backend { get; set; }
        public string? device { get; set; }
        public string? language { get; set; }

        /// <summary>True when the server keeps an inline <c>ref_audio</c> in memory (plan
        /// game-voice-reference §5.3). Missing (older wrapper) or false → the plugin never sends
        /// game audio there and stays on the voice pack.</summary>
        public bool? inline_reference { get; set; }

        /// <summary>Longest inline reference <c>/tts</c> accepts, in seconds (per engine: Qwen 20,
        /// the others 15). Missing (older wrapper) → <see cref="Echokraut.Helper.Functional.GameVoice.InlineReferenceAssembler.DefaultMaxSeconds"/>.</summary>
        public double? inline_ref_max_seconds { get; set; }

        /// <summary>True when <c>POST /asr-check</c> exists.</summary>
        public bool? asr_check { get; set; }

        /// <summary>True when <c>POST /speaker-embedding</c> works with the active engine (§11.3).</summary>
        public bool? speaker_embedding { get; set; }

        /// <summary>Vector space of <c>/speaker-embedding</c> (e.g. <c>xtts-v2-speaker</c>); null without one.</summary>
        public string? speaker_encoder { get; set; }

        /// <summary>Diffusion steps the running wrapper uses; only reported for engine <c>omnivoice</c>.</summary>
        public int? omnivoice_steps { get; set; }

        /// <summary>Optional endpoint groups the wrapper offers (<c>engines</c> = <c>GET /engines</c> and
        /// the uninstall). Missing on older wrappers.</summary>
        public List<string>? features { get; set; }
    }

    /// <summary>Response of the local wrapper's <c>GET /engines</c>. The per-row bytes are what removing
    /// THAT engine frees; rows can count the same folder twice, so they are never summed.</summary>
    public class EchokrauTtsEnginesResponse
    {
        /// <summary>False when the wrapper has no install state (not set up by the installer): nothing is removable.</summary>
        public bool managed { get; set; }
        public string? active { get; set; }
        public long trash_bytes { get; set; }
        public List<EchokrauTtsEngineRow> engines { get; set; } = new();
    }

    /// <summary>One engine of <see cref="EchokrauTtsEnginesResponse"/>.</summary>
    public class EchokrauTtsEngineRow
    {
        public string id { get; set; } = string.Empty;
        public string? name { get; set; }
        public string? group { get; set; }
        public bool installed { get; set; }
        public bool active { get; set; }
        public long model_bytes { get; set; }
        public long venv_bytes { get; set; }
        public bool removable { get; set; }

        /// <summary>Paths relative to their root (<c>models</c> or the wrapper folder) the wrapper's path
        /// guard refuses to delete; never engine ids.</summary>
        public List<string> blocked_by { get; set; } = new();

        /// <summary><c>unsafe_models_dir</c>, <c>invalid_config</c> or null.</summary>
        public string? problem { get; set; }
    }

    /// <summary>Response of the local wrapper's <c>POST /engines/{id}/uninstall</c>.</summary>
    public class EchokrauTtsUninstallResult
    {
        public string engine { get; set; } = string.Empty;

        /// <summary><c>ok</c> or <c>partial</c>.</summary>
        public string status { get; set; } = string.Empty;

        /// <summary>Includes bytes still in the trash (<c>left</c> entries with <c>trash_pending</c>).</summary>
        public long freed_bytes { get; set; }
        public List<EchokrauTtsUninstallDisk> disk { get; set; } = new();
        public List<EchokrauTtsUninstallRemoved> removed { get; set; } = new();
        public List<EchokrauTtsUninstallLeft> left { get; set; } = new();
        public List<string> markers { get; set; } = new();
    }

    /// <summary>Free space of one volume before and after an uninstall; null when the OS could not tell.</summary>
    public class EchokrauTtsUninstallDisk
    {
        public string path { get; set; } = string.Empty;
        public long? free_before { get; set; }
        public long? free_after { get; set; }
    }

    public class EchokrauTtsUninstallRemoved
    {
        public string path { get; set; } = string.Empty;
        public string? root { get; set; }
        public long bytes { get; set; }
    }

    /// <summary>A target the uninstall did not free (yet), with the reason code and, for
    /// <c>rename_failed</c>/<c>trash_failed</c>, the OS error text.</summary>
    public class EchokrauTtsUninstallLeft
    {
        public string path { get; set; } = string.Empty;
        public string? root { get; set; }
        public string reason { get; set; } = string.Empty;
        public long bytes { get; set; }
        public string? error { get; set; }
    }

    /// <summary>Response of EchokrauTTS <c>POST /speaker-embedding</c>.</summary>
    public class EchokrauTtsSpeakerEmbeddingResponse
    {
        public float[]? embedding { get; set; }
        public string? encoder { get; set; }
        public int dim { get; set; }
        public double seconds { get; set; }
    }

    /// <summary>A speaker vector plus the encoder that made it (vectors of different encoders never mix).</summary>
    public sealed record SpeakerEmbedding(float[] Vector, string Encoder);

    /// <summary>Response of EchokrauTTS <c>POST /asr-check</c>.</summary>
    public class EchokrauTtsAsrCheckResponse
    {
        public string? text { get; set; }
        public double seconds { get; set; }
    }
}
