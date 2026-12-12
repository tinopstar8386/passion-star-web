using System.Collections.Concurrent;

namespace PassionStarMCA.Services;

/// <summary>
/// Tracks TikTok gift combo streaks accurately so every tap increments in real time
/// without double-counting repeatEnd frames or duplicate DOM fallback events.
/// </summary>
public sealed class GiftDeduplicator
{
    private sealed class StreakEntry
    {
        public int LastCount;
        public DateTimeOffset LastUpdated;
        public string Source = "";
    }

    private readonly ConcurrentDictionary<string, StreakEntry> _streaks = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _recentProtoKeys = new();
    private DateTimeOffset _lastCleanup = DateTimeOffset.UtcNow;

    /// <summary>
    /// Computes the exact incremental count delta for a protobuf gift packet.
    /// Returns 0 if this frame is a duplicate or repeatEnd echo with no new count.
    /// </summary>
    public int ComputeProtobufDelta(
        string userId,
        string uniqueId,
        string nickname,
        long giftId,
        string giftName,
        long groupId,
        int repeatCount,
        bool repeatEnd,
        string source)
    {
        var now = DateTimeOffset.UtcNow;
        CleanupIfNeeded(now);

        string userKey = !string.IsNullOrWhiteSpace(userId)
            ? userId
            : NormalizeKey(!string.IsNullOrWhiteSpace(uniqueId) ? uniqueId : nickname);
        string giftKey = giftId > 0 ? giftId.ToString() : NormalizeKey(giftName);

        // Mark recent protobuf arrival so DOM fallback ignores the same gift for 3.5 seconds
        string crossKey = $"{NormalizeKey(nickname)}|{NormalizeKey(giftName)}";
        _recentProtoKeys[crossKey] = now;
        if (!string.IsNullOrWhiteSpace(uniqueId))
            _recentProtoKeys[$"{NormalizeKey(uniqueId)}|{NormalizeKey(giftName)}"] = now;

        string streakKey = groupId > 0
            ? $"grp:{userKey}:{giftKey}:{groupId}"
            : $"win:{userKey}:{giftKey}";

        int delta = 0;
        _streaks.AddOrUpdate(
            streakKey,
            _ =>
            {
                delta = Math.Max(1, repeatCount);
                return new StreakEntry { LastCount = repeatCount, LastUpdated = now, Source = source };
            },
            (_, existing) =>
            {
                bool expired = groupId == 0 && (now - existing.LastUpdated).TotalSeconds > 6.5;
                if (expired || repeatCount < existing.LastCount)
                {
                    delta = Math.Max(1, repeatCount);
                    existing.LastCount = repeatCount;
                    existing.LastUpdated = now;
                    existing.Source = source;
                }
                else if (repeatCount > existing.LastCount)
                {
                    delta = repeatCount - existing.LastCount;
                    existing.LastCount = repeatCount;
                    existing.LastUpdated = now;
                    existing.Source = source;
                }
                else
                {
                    // Same repeatCount (e.g., repeatEnd == 1 echo or duplicate transport) -> delta 0
                    delta = 0;
                    existing.LastUpdated = now;
                }
                return existing;
            });

        if (repeatEnd && groupId > 0)
        {
            // Keep entry briefly so late out-of-order packets don't re-trigger, cleanup handles removal
            if (_streaks.TryGetValue(streakKey, out var entry))
                entry.LastUpdated = now;
        }

        return delta;
    }

    /// <summary>
    /// Computes delta for a DOM-scraped gift event; suppresses it if Protobuf already captured the same gift.
    /// </summary>
    public int ComputeDomDelta(string nickname, string giftName, int repeatCount)
    {
        var now = DateTimeOffset.UtcNow;
        CleanupIfNeeded(now);

        string crossKey = $"{NormalizeKey(nickname)}|{NormalizeKey(giftName)}";
        if (_recentProtoKeys.TryGetValue(crossKey, out var protoTs) &&
            (now - protoTs).TotalSeconds < 4.0)
        {
            return 0; // Already captured accurately via Protobuf!
        }

        string domKey = $"dom:{crossKey}";
        int delta = 0;
        _streaks.AddOrUpdate(
            domKey,
            _ =>
            {
                delta = Math.Max(1, repeatCount);
                return new StreakEntry { LastCount = repeatCount, LastUpdated = now, Source = "dom" };
            },
            (_, existing) =>
            {
                if ((now - existing.LastUpdated).TotalSeconds > 6.0 || repeatCount < existing.LastCount)
                {
                    delta = Math.Max(1, repeatCount);
                    existing.LastCount = repeatCount;
                    existing.LastUpdated = now;
                }
                else if (repeatCount > existing.LastCount)
                {
                    delta = repeatCount - existing.LastCount;
                    existing.LastCount = repeatCount;
                    existing.LastUpdated = now;
                }
                else
                {
                    delta = 0;
                    existing.LastUpdated = now;
                }
                return existing;
            });

        return delta;
    }

    private void CleanupIfNeeded(DateTimeOffset now)
    {
        if ((now - _lastCleanup).TotalSeconds < 20) return;
        _lastCleanup = now;

        foreach (var kv in _streaks)
        {
            if ((now - kv.Value.LastUpdated).TotalSeconds > 45)
                _streaks.TryRemove(kv.Key, out _);
        }

        foreach (var kv in _recentProtoKeys)
        {
            if ((now - kv.Value).TotalSeconds > 15)
                _recentProtoKeys.TryRemove(kv.Key, out _);
        }
    }

    public static string NormalizeKey(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        return s.Trim().ToLowerInvariant();
    }
}
