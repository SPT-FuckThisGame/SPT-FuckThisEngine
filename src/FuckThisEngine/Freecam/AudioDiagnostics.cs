using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Audio.SpatialSystem;
using Comfort.Common;
using EFT;
using EFT.EnvironmentEffect;
using UnityEngine;

namespace FuckThisEngine.Freecam;

/// <summary>
/// Debug-only snapshot of what the spatial-audio system believes about the listener and the nearest players, logged
/// every few seconds in a raid while Debug logging is on. Compare a first-person line with a detached-camera line at
/// the same spot to see which input differs.
/// </summary>
internal static class AudioDiagnostics
{
    private const float IntervalSeconds = 3f;
    private const float MaxDistance = 60f;
    private const int MaxPlayers = 5;

    private static readonly List<Player> Nearest = new(MaxPlayers + 1);
    private static readonly StringBuilder Line = new(1024);
    private static float _nextLogTime;

    /// <summary>Logs one snapshot when Debug logging is on and the interval elapsed.</summary>
    internal static void Tick(SpatialAudioSystem system, Player mainPlayer, Vector3 listenerPosition, bool detached)
    {
        if (!Plugin.DebugEnabled || Time.realtimeSinceStartup < _nextLogTime)
        {
            return;
        }

        _nextLogTime = Time.realtimeSinceStartup + IntervalSeconds;
        var listenerRoom = system.ListenerCurrentRoom;
        var environment = EnvironmentManager.Instance;
        Line.Clear();
        Line.Append("[audio] detached=").Append(detached)
            .Append(" listener=").Append(Format(listenerPosition))
            .Append(" room=").Append(Describe(listenerRoom))
            .Append(" outdoorRoom=").Append(system.ListenerCurrentOutdoorRoomID)
            .Append(" env=").Append(environment != null ? environment.Environment.ToString() : "none");

        CollectNearest(mainPlayer, listenerPosition);
        foreach (var player in Nearest)
        {
            Line.Append(" | ").Append(player.Profile.Nickname)
                .Append(" d=").Append(Vector3.Distance(player.Position, listenerPosition).ToString("0.0", CultureInfo.InvariantCulture))
                .Append(" dy=").Append((player.Position.y - listenerPosition.y).ToString("0.0", CultureInfo.InvariantCulture));
            if (!system.TryGetPlayerAudioContainer(player.Id, out var container))
            {
                Line.Append(" no container");
                continue;
            }

            var room = container.CurrentAudioRoom;
            Line.Append(" room=").Append(Describe(room))
                .Append(" same=").Append(room.IsValid && listenerRoom.IsValid && room.ID == listenerRoom.ID)
                .Append(" diffEnv=").Append(room.IsValid && listenerRoom.IsValid && system.IsSourceAndListenerInDiffEnvironment(room))
                .Append(" iso=").Append(F(room.IsValid && listenerRoom.IsValid ? system.GetIsolationFactor(room) : -1f))
                .Append(" occ=").Append(F(container.OcclusionEffect))
                .Append(" obs=").Append(F(container.ObstructionEffect))
                .Append(" prop=").Append(F(container.PropagationEffect));
            if (container.Count > 0)
            {
                Line.Append(" vol=").Append(F(container[0].OcclusionVolumeFactor));
            }
        }

        Plugin.LogDebug(Line.ToString());
    }

    private static void CollectNearest(Player mainPlayer, Vector3 position)
    {
        Nearest.Clear();
        var players = Singleton<GameWorld>.Instance.AllAlivePlayersList;
        for (var i = 0; i < players.Count; i++)
        {
            var player = players[i];
            if (player == null || player == mainPlayer || (player.Position - position).sqrMagnitude > MaxDistance * MaxDistance)
            {
                continue;
            }

            var index = Nearest.Count;
            var sqr = (player.Position - position).sqrMagnitude;
            while (index > 0 && (Nearest[index - 1].Position - position).sqrMagnitude > sqr)
            {
                index--;
            }

            if (index < MaxPlayers)
            {
                Nearest.Insert(index, player);
                if (Nearest.Count > MaxPlayers)
                {
                    Nearest.RemoveAt(MaxPlayers);
                }
            }
        }
    }

    private static string Describe(ISpatialAudioRoom room)
    {
        return room == null || !room.IsValid ? "none" : room.Name + "(" + room.ID + "," + room.Type + ")";
    }

    private static string Format(Vector3 v)
    {
        return "(" + F(v.x) + "," + F(v.y) + "," + F(v.z) + ")";
    }

    private static string F(float value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}
