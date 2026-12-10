namespace Echokraut.DataClasses
{
    /// <summary>Where <c>IEchokrauTtsEngineStorageService</c> stands with the local wrapper's engine list.</summary>
    public enum EngineStorageState
    {
        /// <summary>Never refreshed.</summary>
        Idle,
        /// <summary>No local wrapper started by this plugin is running; nothing was asked.</summary>
        NotRunning,
        Loading,
        /// <summary><c>/health</c> has no <c>engines</c> feature (older wrapper); only <c>/health</c> was asked.</summary>
        Unsupported,
        Loaded,
        /// <summary><c>managed: false</c>: rows are shown, nothing is removable.</summary>
        NotManaged,
        /// <summary>Loading failed; the reason is in <c>LastRefusal</c>.</summary>
        Failed,
    }

    /// <summary>
    /// Why the wrapper (or the way to it) refused a request: the wrapper's <c>detail.reason</c>, or one the
    /// plugin derives (<c>unauthorized</c>, <c>wrapper_too_old</c>, <c>http_&lt;status&gt;</c>,
    /// <c>unreachable</c>, <c>timeout</c>). <see cref="Message"/> is the wrapper's own text, for the log.
    /// </summary>
    public sealed record EngineStorageRefusal(string Reason, string? Message)
    {
        public const string Unauthorized = "unauthorized";
        public const string WrapperTooOld = "wrapper_too_old";
        public const string Unreachable = "unreachable";
        public const string Timeout = "timeout";
        /// <summary>A 2xx body that is not the documented JSON shape.</summary>
        public const string InvalidResponse = "invalid_response";
        public const string HttpPrefix = "http_";
    }
}
