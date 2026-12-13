using System.IO;
using System.IO.Compression;
using System.Text.Json;
using PassionStarMCA.Models;

namespace PassionStarMCA.Capture;

public sealed record DecodedGiftPacket
{
    public long GiftId { get; init; }
    public string GiftName { get; init; } = "";
    public string GiftIconUrl { get; init; } = "";
    public int DiamondCount { get; init; }
    public int GiftType { get; init; }
    public int RepeatCount { get; init; } = 1;
    public int ComboCount { get; init; }
    public bool RepeatEnd { get; init; }
    public long GroupId { get; init; }
    public string UserId { get; init; } = "";
    public string UniqueId { get; init; } = "";
    public string Nickname { get; init; } = "";
    public string AvatarUrl { get; init; } = "";
    public long RoomFanTicketCount { get; init; }
}

public sealed record DecodedChatPacket(string UserId, string UniqueId, string Nickname, string Comment);

public sealed record DecodedRoomBatch
{
    public List<DecodedGiftPacket> Gifts { get; } = [];
    public List<DecodedChatPacket> Chats { get; } = [];
    public int? ViewerCount { get; set; }
    public long? RoomFanTicketCount { get; set; }
    public long LikeDelta { get; set; }
    public long? TotalLikes { get; set; }
    public int MemberEvents { get; set; }
    public bool StreamEnded { get; set; }
    public int MessagesDecoded { get; set; }
    public bool HasLiveActivity =>
        Gifts.Count > 0 || Chats.Count > 0 || LikeDelta > 0 || MemberEvents > 0 || (ViewerCount.HasValue && ViewerCount.Value > 0);
}

/// <summary>
/// Decodes TikTok LIVE WebSocket PushFrame and HTTP /webcast/im/fetch/ WebcastResponse protobuf payloads,
/// plus /webcast/gift/list/ JSON gift catalog responses.
/// </summary>
public static class TikTokWebcastDecoder
{
    public static DecodedRoomBatch DecodePushFrame(ReadOnlySpan<byte> frameBytes)
    {
        var batch = new DecodedRoomBatch();
        if (frameBytes.Length < 4) return batch;

        string payloadEncoding = "";
        string payloadType = "";
        bool compressHeaderGzip = false;
        byte[]? payload = null;

        var reader = new ProtobufWireReader(frameBytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            switch (field)
            {
                case 5 when wireType == 2: // repeated HeadersList
                    if (reader.TryReadBytes(out var hdrBytes))
                    {
                        var (k, v) = ReadKeyValueHeader(hdrBytes);
                        if (string.Equals(k, "compress_type", StringComparison.OrdinalIgnoreCase) &&
                            string.Equals(v, "gzip", StringComparison.OrdinalIgnoreCase))
                        {
                            compressHeaderGzip = true;
                        }
                    }
                    break;
                case 6 when wireType == 2:
                    payloadEncoding = reader.ReadString();
                    break;
                case 7 when wireType == 2:
                    payloadType = reader.ReadString();
                    break;
                case 8 when wireType == 2:
                    if (reader.TryReadBytes(out var rawPayload) && !rawPayload.IsEmpty)
                        payload = rawPayload.ToArray();
                    break;
                default:
                    if (!reader.SkipField(wireType)) return batch;
                    break;
            }
        }

        if (payload is null || payload.Length == 0)
            return batch;

        // Heartbeats / ack frames don't carry room messages
        if (!string.IsNullOrEmpty(payloadType) &&
            !string.Equals(payloadType, "msg", StringComparison.OrdinalIgnoreCase))
            return batch;

        ReadOnlySpan<byte> responseBytes = payload;
        bool isGzipMagic = payload.Length >= 2 && payload[0] == 0x1F && payload[1] == 0x8B;
        if (isGzipMagic || compressHeaderGzip || string.Equals(payloadEncoding, "gzip", StringComparison.OrdinalIgnoreCase))
        {
            if (TryGunzip(payload, out var inflated))
                responseBytes = inflated;
            else
                return batch;
        }

        return DecodeWebcastResponse(responseBytes);
    }

    public static DecodedRoomBatch DecodeWebcastResponse(ReadOnlySpan<byte> responseBytes)
    {
        var batch = new DecodedRoomBatch();
        if (responseBytes.Length < 4) return batch;

        // If raw response itself is gzipped
        if (responseBytes.Length >= 2 && responseBytes[0] == 0x1F && responseBytes[1] == 0x8B)
        {
            if (!TryGunzip(responseBytes.ToArray(), out var inflated))
                return batch;
            responseBytes = inflated;
        }

        var reader = new ProtobufWireReader(responseBytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 1 && wireType == 2 && reader.TryReadBytes(out var msgBytes))
            {
                DecodeSingleMessage(msgBytes, batch);
            }
            else
            {
                if (!reader.SkipField(wireType)) break;
            }
        }

        return batch;
    }

    private static void DecodeSingleMessage(ReadOnlySpan<byte> msgBytes, DecodedRoomBatch batch)
    {
        string method = "";
        ReadOnlySpan<byte> payload = ReadOnlySpan<byte>.Empty;

        var reader = new ProtobufWireReader(msgBytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 1 && wireType == 2)
                method = reader.ReadString();
            else if (field == 2 && wireType == 2)
                reader.TryReadBytes(out payload);
            else if (!reader.SkipField(wireType))
                break;
        }

        if (string.IsNullOrEmpty(method) || payload.IsEmpty)
            return;

        batch.MessagesDecoded++;

        switch (method)
        {
            case "WebcastGiftMessage":
                var gift = DecodeGiftMessage(payload);
                if (gift is not null)
                {
                    batch.Gifts.Add(gift);
                    if (gift.RoomFanTicketCount > (batch.RoomFanTicketCount ?? 0))
                        batch.RoomFanTicketCount = gift.RoomFanTicketCount;
                }
                break;

            case "WebcastUpdateFanTicketMessage":
                var fanTickets = DecodeUpdateFanTicketCount(payload);
                if (fanTickets.HasValue && fanTickets.Value > (batch.RoomFanTicketCount ?? 0))
                    batch.RoomFanTicketCount = fanTickets.Value;
                break;

            case "WebcastRoomUserSeqMessage":
                var viewers = DecodeRoomUserSeqViewerCount(payload);
                if (viewers.HasValue)
                    batch.ViewerCount = viewers.Value;
                break;

            case "WebcastLikeMessage":
                var (delta, total) = DecodeLikeMessage(payload);
                batch.LikeDelta += delta;
                if (total.HasValue) batch.TotalLikes = total.Value;
                break;

            case "WebcastChatMessage":
                var chat = DecodeChatMessage(payload);
                if (chat is not null)
                    batch.Chats.Add(chat);
                break;

            case "WebcastMemberMessage":
                batch.MemberEvents++;
                break;

            case "WebcastControlMessage":
                if (DecodeControlAction(payload) == 3)
                    batch.StreamEnded = true;
                break;
        }
    }

    private static int DecodeControlAction(ReadOnlySpan<byte> payload)
    {
        var reader = new ProtobufWireReader(payload);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 2 && wireType == 0 && reader.TryReadVarint(out ulong action))
                return (int)action;
            if (!reader.SkipField(wireType)) break;
        }
        return 0;
    }

    private static long? DecodeUpdateFanTicketCount(ReadOnlySpan<byte> payload)
    {
        long best = 0;
        var reader = new ProtobufWireReader(payload);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            // Field 2 is roomFanTicketCount in WebcastUpdateFanTicketMessage
            if (field == 2 && wireType == 0 && reader.TryReadVarint(out ulong v) && (long)v > best)
                best = (long)v;
            else if (!reader.SkipField(wireType)) break;
        }
        return best > 0 ? best : null;
    }

    private static DecodedGiftPacket? DecodeGiftMessage(ReadOnlySpan<byte> payload)
    {
        long giftId = 0;
        long fanTicketCount = 0;
        long roomFanTicketCount = 0;
        int repeatCount = 0;
        int comboCount = 0;
        bool repeatEnd = false;
        long groupId = 0;

        string userId = "", uniqueId = "", nickname = "", avatarUrl = "";
        string giftName = "", giftIconUrl = "";
        int diamondCount = 0, giftType = 0;

        var reader = new ProtobufWireReader(payload);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            switch (field)
            {
                case 2 when wireType == 0:
                    if (reader.TryReadVarint(out ulong gid)) giftId = (long)gid;
                    break;
                case 3 when wireType == 0:
                    if (reader.TryReadVarint(out ulong ftc)) fanTicketCount = (long)ftc;
                    break;
                case 5 when wireType == 0:
                    if (reader.TryReadVarint(out ulong rc)) repeatCount = (int)rc;
                    break;
                case 6 when wireType == 0:
                    if (reader.TryReadVarint(out ulong cc)) comboCount = (int)cc;
                    break;
                case 7 when wireType == 2:
                    if (reader.TryReadBytes(out var userBytes))
                        (userId, uniqueId, nickname, avatarUrl) = DecodeUser(userBytes);
                    break;
                case 9 when wireType == 0:
                    if (reader.TryReadVarint(out ulong re)) repeatEnd = re != 0;
                    break;
                case 11 when wireType == 0:
                    if (reader.TryReadVarint(out ulong grp)) groupId = (long)grp;
                    break;
                case 15 when wireType == 2:
                    if (reader.TryReadBytes(out var giftBytes))
                        (giftName, giftIconUrl, diamondCount, giftType) = DecodeGiftStruct(giftBytes);
                    break;
                case 22 when wireType == 0:
                    if (reader.TryReadVarint(out ulong rftc)) roomFanTicketCount = (long)rftc;
                    break;
                default:
                    if (!reader.SkipField(wireType)) goto Done;
                    break;
            }
        }

    Done:
        if (giftId == 0 && string.IsNullOrWhiteSpace(giftName))
            return null;

        int effectiveCount = Math.Max(1, Math.Max(repeatCount, comboCount));
        long bestRoomTotal = roomFanTicketCount > 0 ? roomFanTicketCount : fanTicketCount;
        return new DecodedGiftPacket
        {
            GiftId = giftId,
            GiftName = giftName,
            GiftIconUrl = giftIconUrl,
            DiamondCount = diamondCount,
            GiftType = giftType,
            RepeatCount = effectiveCount,
            ComboCount = comboCount,
            RepeatEnd = repeatEnd,
            GroupId = groupId,
            UserId = userId,
            UniqueId = uniqueId,
            Nickname = string.IsNullOrWhiteSpace(nickname) ? uniqueId : nickname,
            AvatarUrl = avatarUrl,
            RoomFanTicketCount = bestRoomTotal
        };
    }

    private static (string Name, string IconUrl, int DiamondCount, int GiftType) DecodeGiftStruct(ReadOnlySpan<byte> bytes)
    {
        string name = "";
        string describe = "";
        string iconUrl = "";
        int diamondCount = 0;
        int giftType = 0;

        var reader = new ProtobufWireReader(bytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            switch (field)
            {
                case 1 when wireType == 2: // Image
                    if (reader.TryReadBytes(out var imgBytes))
                        iconUrl = DecodeImageFirstUrl(imgBytes);
                    break;
                case 2 when wireType == 2: // describe
                    describe = reader.ReadString();
                    break;
                case 11 when wireType == 0: // type
                    if (reader.TryReadVarint(out ulong t)) giftType = (int)t;
                    break;
                case 12 when wireType == 0: // diamond_count
                    if (reader.TryReadVarint(out ulong dc)) diamondCount = (int)dc;
                    break;
                case 16 when wireType == 2: // name
                    name = reader.ReadString();
                    break;
                default:
                    if (!reader.SkipField(wireType)) goto Done;
                    break;
            }
        }

    Done:
        if (string.IsNullOrWhiteSpace(name)) name = describe;
        return (name, iconUrl, diamondCount, giftType);
    }

    private static (string UserId, string UniqueId, string Nickname, string AvatarUrl) DecodeUser(ReadOnlySpan<byte> bytes)
    {
        string userId = "";
        string nickname = "";
        string uniqueId = "";
        string avatarUrl = "";

        var reader = new ProtobufWireReader(bytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            switch (field)
            {
                case 1 when wireType == 0:
                    if (reader.TryReadVarint(out ulong id)) userId = id.ToString();
                    break;
                case 3 when wireType == 2:
                    nickname = reader.ReadString();
                    break;
                case 9 when wireType == 2: // avatar_thumb
                    if (reader.TryReadBytes(out var imgBytes) && string.IsNullOrEmpty(avatarUrl))
                        avatarUrl = DecodeImageFirstUrl(imgBytes);
                    break;
                case 10 when wireType == 2: // avatar_medium fallback
                    if (reader.TryReadBytes(out var imgBytes2) && string.IsNullOrEmpty(avatarUrl))
                        avatarUrl = DecodeImageFirstUrl(imgBytes2);
                    break;
                case 38 when wireType == 2: // display_id / uniqueId
                    uniqueId = reader.ReadString();
                    break;
                default:
                    if (!reader.SkipField(wireType)) goto Done;
                    break;
            }
        }

    Done:
        return (userId, uniqueId, nickname, avatarUrl);
    }

    private static string DecodeImageFirstUrl(ReadOnlySpan<byte> bytes)
    {
        var reader = new ProtobufWireReader(bytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 1 && wireType == 2)
            {
                var url = reader.ReadString();
                if (!string.IsNullOrWhiteSpace(url) && url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    return url;
            }
            else if (!reader.SkipField(wireType))
            {
                break;
            }
        }
        return "";
    }

    private static int? DecodeRoomUserSeqViewerCount(ReadOnlySpan<byte> payload)
    {
        var reader = new ProtobufWireReader(payload);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 3 && wireType == 0 && reader.TryReadVarint(out ulong total))
                return (int)total;
            if (!reader.SkipField(wireType)) break;
        }
        return null;
    }

    private static (long Delta, long? Total) DecodeLikeMessage(ReadOnlySpan<byte> payload)
    {
        long delta = 0;
        long? total = null;
        var reader = new ProtobufWireReader(payload);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 2 && wireType == 0 && reader.TryReadVarint(out ulong c))
                delta = (long)c;
            else if (field == 3 && wireType == 0 && reader.TryReadVarint(out ulong t))
                total = (long)t;
            else if (!reader.SkipField(wireType))
                break;
        }
        return (delta, total);
    }

    private static DecodedChatPacket? DecodeChatMessage(ReadOnlySpan<byte> payload)
    {
        string userId = "", uniqueId = "", nickname = "", comment = "";
        var reader = new ProtobufWireReader(payload);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 2 && wireType == 2 && reader.TryReadBytes(out var userBytes))
                (userId, uniqueId, nickname, _) = DecodeUser(userBytes);
            else if (field == 3 && wireType == 2)
                comment = reader.ReadString();
            else if (!reader.SkipField(wireType))
                break;
        }

        if (string.IsNullOrWhiteSpace(comment)) return null;
        return new DecodedChatPacket(userId, uniqueId, string.IsNullOrWhiteSpace(nickname) ? uniqueId : nickname, comment);
    }

    private static (string Key, string Value) ReadKeyValueHeader(ReadOnlySpan<byte> bytes)
    {
        string key = "", val = "";
        var reader = new ProtobufWireReader(bytes);
        while (reader.TryReadTag(out int field, out int wireType))
        {
            if (field == 1 && wireType == 2) key = reader.ReadString();
            else if (field == 2 && wireType == 2) val = reader.ReadString();
            else if (!reader.SkipField(wireType)) break;
        }
        return (key, val);
    }

    private static bool TryGunzip(byte[] compressed, out byte[] decompressed)
    {
        try
        {
            using var input = new MemoryStream(compressed);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);
            decompressed = output.ToArray();
            return true;
        }
        catch
        {
            decompressed = [];
            return false;
        }
    }

    /// <summary>
    /// Parses TikTok's /webcast/gift/list/ JSON response into GiftCatalogItem list.
    /// </summary>
    public static List<GiftCatalogItem> ParseGiftCatalogJson(string json)
    {
        var results = new List<GiftCatalogItem>();
        if (string.IsNullOrWhiteSpace(json)) return results;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("data", out var data)) return results;

            if (data.TryGetProperty("gifts", out var giftsArr) && giftsArr.ValueKind == JsonValueKind.Array)
            {
                ExtractGiftsFromArray(giftsArr, results);
            }

            if (data.TryGetProperty("pages", out var pagesArr) && pagesArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var page in pagesArr.EnumerateArray())
                {
                    if (page.TryGetProperty("gifts", out var pageGifts) && pageGifts.ValueKind == JsonValueKind.Array)
                        ExtractGiftsFromArray(pageGifts, results);
                }
            }
        }
        catch
        {
            // Ignore malformed JSON
        }

        return results;
    }

    private static void ExtractGiftsFromArray(JsonElement arr, List<GiftCatalogItem> results)
    {
        var seen = new HashSet<long>(results.Select(r => r.GiftId));
        foreach (var g in arr.EnumerateArray())
        {
            if (!g.TryGetProperty("id", out var idEl) || !idEl.TryGetInt64(out long id) || id <= 0)
                continue;
            if (!seen.Add(id)) continue;

            string name = g.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
            string describe = g.TryGetProperty("describe", out var dEl) ? dEl.GetString() ?? "" : "";
            int diamonds = g.TryGetProperty("diamond_count", out var dcEl) && dcEl.TryGetInt32(out int d) ? d : 0;
            int type = g.TryGetProperty("type", out var tEl) && tEl.TryGetInt32(out int t) ? t : 0;

            string iconUrl = "";
            if (g.TryGetProperty("image", out var imgEl) &&
                imgEl.TryGetProperty("url_list", out var urls) &&
                urls.ValueKind == JsonValueKind.Array)
            {
                foreach (var u in urls.EnumerateArray())
                {
                    var s = u.GetString();
                    if (!string.IsNullOrWhiteSpace(s)) { iconUrl = s; break; }
                }
            }

            if (!string.IsNullOrWhiteSpace(name))
            {
                results.Add(new GiftCatalogItem
                {
                    GiftId = id,
                    Name = name,
                    DiamondCount = diamonds,
                    IconUrl = iconUrl,
                    Describe = describe,
                    GiftType = type
                });
            }
        }
    }
}
