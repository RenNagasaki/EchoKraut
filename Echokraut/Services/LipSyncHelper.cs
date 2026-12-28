using Echotools.Logging.Services;
using Dalamud.Plugin.Services;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Task = System.Threading.Tasks.Task;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Echokraut.Helper.Functional;
using Echokraut.DataClasses;
using System.Threading;

namespace Echokraut.Services
{
    public class LipSyncHelper : ILipSyncHelper
    {
        private readonly ILogService _log;
        private readonly IFramework _framework;
        private readonly ILipSyncActors _actors;
        // Framework thread only.
        private readonly LipSyncHolds _holds = new();

        public LipSyncHelper(ILogService log, IFramework framework, ILipSyncActors actors)
        {
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _framework = framework ?? throw new ArgumentNullException(nameof(framework));
            _actors = actors ?? throw new ArgumentNullException(nameof(actors));
        }

        // ActionTimeline exd sheet; the speak timeline loops for as long as the override is set.
        private const ushort SpeakNone = 0;
        private const ushort SpeakNormalLong = GameLipsHold.SpeakNormalLong;
        private const byte EmoteLoop = (byte)CharacterModes.EmoteLoop;

        private const int PollMs = 50;
        private const uint LipsSlot = 7;
        private static readonly TimeSpan MaxGameLipsHold = TimeSpan.FromSeconds(15);
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _gameLipsHolds = [];
        // Safety net if neither Ended nor TryStopLipSync ever arrives.
        private static readonly TimeSpan MaxLipSync = TimeSpan.FromMinutes(5);

        private readonly ConcurrentDictionary<string, CancellationTokenSource> _runningTasks = [];

        private string GetTaskId(VoiceMessage message)
        {
            if (!string.IsNullOrEmpty(message.Speaker?.Name)) return message.Speaker.Name;
            if (message.NpcBaseId != 0) return message.NpcBaseId.ToString();
            return message.EventId.Id.ToString();
        }

        public async Task TryLipSync(VoiceMessage message, Func<VoiceAudibility> audibility)
        {
            TryStopLipSync(message);
            ReleaseGameLips(GetTaskId(message));

            string speakerName = message.Speaker.Name;
            // Read once and on the framework thread: the queue clears SpeakerObj as soon as the line
            // is cancelled or done, and Dalamud throws when BaseId is read from another thread.
            uint baseId = await _framework.RunOnFrameworkThread(() => ReadBaseId(message));

            if (!await _framework.RunOnFrameworkThread(() => PrepareSpeaker(speakerName, baseId)))
            {
                _log.Debug(nameof(TryLipSync),
                                $"No lipsync target found for speaker {message.Speaker.Name} ({message.NpcBaseId})",
                                message.EventId);
                return;
            }

            CancellationTokenSource cts = new(MaxLipSync);
            string taskId = GetTaskId(message);
            if (!_runningTasks.TryAdd(taskId, cts))
            {
                cts.Dispose();
                _log.Debug(nameof(TryLipSync),
                                $"Could not add CTS for {taskId}, task already running.", message.EventId);
                return;
            }

            CancellationToken token = cts.Token;
            LipSyncActor? animated = null;
            bool moving = false;
            var started = DateTime.UtcNow;

            try
            {
                while (!token.IsCancellationRequested)
                {
                    var state = audibility();
                    if (state == VoiceAudibility.Ended) break;

                    bool audible = state == VoiceAudibility.Audible;
                    if (audible != moving)
                    {
                        moving = audible;
                        _log.Debug(nameof(TryLipSync),
                                   $"Lips {(moving ? "start" : "stop")} after {(DateTime.UtcNow - started).TotalMilliseconds:0}ms",
                                   message.EventId);
                        if (moving)
                        {
                            animated = await _framework.RunOnFrameworkThread(() => StartLips(speakerName, baseId, cts));
                        }
                        else
                        {
                            await StopLips(animated, cts, message.EventId);
                            animated = null;
                        }
                    }

                    await Task.Delay(PollMs, token);
                }
            }
            catch (TaskCanceledException) { }
            catch (Exception ex)
            {
                _log.Error(nameof(TryLipSync), ex.ToString(), message.EventId);
            }
            finally
            {
                await StopLips(animated, cts, message.EventId);

                // Only our own entry: a newer line of the same speaker may already have registered.
                _runningTasks.TryRemove(new KeyValuePair<string, CancellationTokenSource>(taskId, cts));
                cts.Dispose();
                _log.Debug(nameof(TryLipSync), $"LipSync ended after {(DateTime.UtcNow - started).TotalMilliseconds:0}ms",
                           message.EventId);
            }
        }

        public void TryStopLipSync(VoiceMessage message)
        {
            string taskId = GetTaskId(message);
            ReleaseGameLips(taskId);
            if (_runningTasks.TryRemove(taskId, out CancellationTokenSource? cts))
            {
                try
                {
                    _log.Debug(nameof(TryStopLipSync), $"StopLipSync cancelling CTS for {taskId}",
                                    message.EventId);
                    cts.Cancel();
                }
                catch (ObjectDisposedException) { }
            }
        }

        private static uint ReadBaseId(VoiceMessage message)
            => message.NpcBaseId != 0 ? message.NpcBaseId : message.SpeakerObj?.BaseId ?? 0;

        private bool PrepareSpeaker(string name, uint baseId)
        {
            if (FindActor(name, baseId) is not { } actor) return false;
            // A one-frame kick of the released game-lips hold can still be pending on the face.
            if (!_holds.IsHeld(actor) && _actors.ReadPose(actor.Address).LipsOverride == SpeakNormalLong)
                _actors.SetLipsOverride(actor.Address, SpeakNone);
            return true;
        }

        private LipSyncActor? StartLips(string name, uint baseId, object owner)
        {
            if (FindActor(name, baseId) is not { } actor) return null;
            _holds.Take(actor, owner, _actors.ReadPose(actor.Address), EmoteLoop);
            _actors.SetMode(actor.Address, EmoteLoop, 0);
            _actors.SetLipsOverride(actor.Address, SpeakNormalLong);
            return actor;
        }

        // Resets the very character StartLips changed, visible or not: a new search by name can miss it,
        // and a character left in EmoteLoop slides instead of walking.
        private Task StopLips(LipSyncActor? animated, object owner, EKEventId eventId)
        {
            if (animated is not { } actor) return Task.CompletedTask;
            return _framework.RunOnFrameworkThread(() =>
            {
                if (_holds.Release(actor, owner) is not { } original) return;
                if (!_actors.Candidates().Any(c => c.IsCharacter && c.Address == actor.Address && c.ObjectId == actor.ObjectId))
                {
                    _log.Debug(nameof(StopLips), "Animated character is gone, nothing to reset", eventId);
                    return;
                }

                var current = _actors.ReadPose(actor.Address);
                if (current.Mode == EmoteLoop)
                    _actors.SetMode(actor.Address, original.Mode, original.ModeParam);
                if (current.LipsOverride == SpeakNormalLong)
                    _actors.SetLipsOverride(actor.Address, SpeakNone);
            });
        }

        public void HoldGameLips(string speakerName, uint baseId, EKEventId eventId)
        {
            if (string.IsNullOrEmpty(speakerName)) return;
            ReleaseGameLips(speakerName);
            var cts = new CancellationTokenSource(MaxGameLipsHold);
            if (!_gameLipsHolds.TryAdd(speakerName, cts)) { cts.Dispose(); return; }

            // Called from the addon update: kick at once, every frame of delay shows on the face.
            ushort first = _framework.IsInFrameworkUpdateThread ? HoldStep(speakerName, baseId, false) : (ushort)0;

            _ = Task.Run(async () =>
            {
                bool kickPending = first != 0;
                try
                {
                    ushort kicked = first;
                    while (!cts.Token.IsCancellationRequested)
                    {
                        if (kicked != 0)
                        {
                            _log.Debug(nameof(HoldGameLips), $"Stopped the game's own lip timeline {kicked} on {speakerName}", eventId);
                            await _framework.DelayTicks(1, cts.Token);
                        }
                        else
                        {
                            await Task.Delay(PollMs, cts.Token);
                        }
                        bool pending = kickPending;
                        kicked = await _framework.RunOnFrameworkThread(() => cts.Token.IsCancellationRequested ? (ushort)0 : HoldStep(speakerName, baseId, pending));
                        kickPending = kicked != 0;
                    }
                }
                catch (TaskCanceledException) { }
                catch (Exception ex)
                {
                    _log.Error(nameof(HoldGameLips), ex.ToString(), eventId);
                }
                finally
                {
                    // Released between kick and drop: our one-frame override would otherwise stay on the face.
                    if (kickPending)
                        await DropPendingKick(speakerName, baseId, eventId);
                    _gameLipsHolds.TryRemove(new KeyValuePair<string, CancellationTokenSource>(speakerName, cts));
                    cts.Dispose();
                }
            });
        }

        private async Task DropPendingKick(string speakerName, uint baseId, EKEventId eventId)
        {
            try
            {
                await _framework.RunOnFrameworkThread(() => HoldStep(speakerName, baseId, true, kickAllowed: false));
            }
            catch (Exception ex)
            {
                _log.Error(nameof(HoldGameLips), ex.ToString(), eventId);
            }
        }

        public Task<bool> HoldGameLipsWhile(string speakerName, uint baseId, EKEventId eventId, Func<Task<bool>> process)
        {
            HoldGameLips(speakerName, baseId, eventId);
            Task<bool> voiced;
            try { voiced = process(); }
            catch
            {
                ReleaseGameLips(speakerName);
                throw;
            }
            _ = voiced.ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully || !t.Result)
                    ReleaseGameLips(speakerName);
            }, TaskScheduler.Default);
            return voiced;
        }

        public void ReleaseGameLips(string speakerName)
        {
            if (!_gameLipsHolds.TryRemove(speakerName, out var cts)) return;
            try { cts.Cancel(); } catch (ObjectDisposedException) { }
        }

        // Clearing the slot id alone leaves the running animation on the face (measured 2026-12-02).
        // Returns the game timeline it replaced by a kick, 0 otherwise.
        private ushort HoldStep(string speakerName, uint baseId, bool kickPending, bool kickAllowed = true)
        {
            if (FindActor(speakerName, baseId) is not { } actor) return 0;
            ushort current = _actors.ReadSlotTimeline(actor.Address, LipsSlot);
            switch (GameLipsHold.Next(_actors.ReadPose(actor.Address).LipsOverride, current, _runningTasks.ContainsKey(speakerName), kickPending))
            {
                case GameLipsStep.DropKick:
                    _actors.SetLipsOverride(actor.Address, SpeakNone);
                    return 0;
                case GameLipsStep.Kick when kickAllowed:
                    _actors.SetLipsOverride(actor.Address, SpeakNormalLong);
                    return current;
                default:
                    return 0;
            }
        }

        private LipSyncActor? FindActor(string name, uint baseId)
        {
            var candidates = _actors.Candidates().ToList();
            IntPtr address = LipSyncPlan.SelectTarget(candidates, name, baseId);
            return address == IntPtr.Zero
                ? null
                : new LipSyncActor(address, candidates.First(c => c.Address == address).ObjectId);
        }
    }
}
