using Echokraut.DataClasses;
using Echotools.Logging.Enums;

namespace Echokraut.Services;

public interface IAddonCancelService
{
    /// <summary>
    /// Stops <paramref name="message"/> and flushes the queue of <paramref name="source"/>, the addon the advance or
    /// close came from. On an advance the message's own source is flushed too when it differs: the message is the
    /// last published speaker, which lags behind the addon now that lines are processed off the framework thread.
    /// </summary>
    void Cancel(VoiceMessage? message, TextSource source, bool dialogClosed = false);
}
