using Echokraut.DataClasses;
using System;
using System.Threading.Tasks;

namespace Echokraut.Services;

public interface ILipSyncHelper
{
    Task TryLipSync(VoiceMessage message, TimeSpan? audioDuration = null);
    void TryStopLipSync(VoiceMessage message);
}
