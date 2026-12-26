#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Mock;

/// <summary>
/// Photos in the mock, following desktop/api/API.md ("Photos"), as the Linux app's mock has them.
/// The ops are always answered (<c>photosOff</c>: as a build with the photo gate shut, no attach
/// button and every other op NOT_AVAILABLE_YET). <c>attachments.stage</c> gives an empty file in
/// the mock's own temporary folder, <c>attachments.send</c> reads and deletes it in every outcome,
/// and the photo goes with progress, a receipt and <c>delivered</c>.
/// <para>
/// With <c>mediaDemo</c> the chats also hold the demo rows (a photo from Ali and one of yours, a
/// photo that is gone and a file this version does not open in Mina's chat) and, after the first
/// events.poll, a photo from Ali that is offered, comes in piece by piece and turns ready, with a
/// right to left caption. Off by default, so the demo replay stays as it was for a build whose
/// screens do not show photos yet.
/// </para>
/// <para>
/// The demo photos are drawn pictures (Mock/Demo: a sky, hills and water, the Linux app's files),
/// made by the Mac app's PhotoPrep: no real photo, no metadata.
/// </para>
/// </summary>
public sealed partial class MockRaven
{
    private const int PhotoMaxBytes = 1_048_576;
    private const int PreviewMaxB64 = 2_048;
    private const int ReadPieceMaxBytes = 524_288;

    private static readonly (string Photo, string Preview, int Width, int Height)[] DemoPhotos =
    {
        ("demo-photo-0.jpg", "demo-photo-0-preview.jpg", 1600, 1200),
        ("demo-photo-1.jpg", "demo-photo-1-preview.jpg", 1200, 1600),
        ("demo-photo-2.jpg", "demo-photo-2-preview.jpg", 1600, 900),
    };

    /// <summary>The demo photo's caption: "sunset" in Arabic, so it stands on the right.</summary>
    internal const string DemoRightToLeftCaption = "غروب الشمس";

    private readonly bool _mediaDemo;
    private readonly bool _photosOff;
    private readonly Dictionary<string, byte[]> _photoBytes = new(StringComparer.Ordinal);
    private string? _stageDir;
    private long _nextMediaId;

    /// <summary>A demo image embedded in debug builds (Mock/Demo).</summary>
    internal static byte[] DemoImage(string name)
    {
        using Stream? stream = typeof(MockRaven).Assembly.GetManifestResourceStream("Raven.Mock.Demo." + name);
        if (stream is null) throw new InvalidOperationException("The demo image " + name + " is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>32 lower case hex characters, as the engine's attachment ids.</summary>
    private string NewMediaId()
    {
        _nextMediaId++;
        return "000000006d6f636b" + _nextMediaId.ToString("x16", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Attachment DemoPhoto(string id, string state, int demo, bool done, string caption)
    {
        (string photo, string preview, int width, int height) = DemoPhotos[demo];
        int bytes = DemoImage(photo).Length;
        return new Attachment
        {
            Id = id,
            Kind = AttachmentKinds.Photo,
            State = state,
            Bytes = bytes,
            BytesDone = done ? bytes : 0,
            Width = width,
            Height = height,
            PreviewB64 = Convert.ToBase64String(DemoImage(preview)),
            Caption = caption,
        };
    }

    /// <summary>The demo rows with photos (mediaDemo only), before the demo starts and already read.</summary>
    private void SeedMedia(long now)
    {
        Friend ali = FindFriend(AliAddress);
        Friend mina = FindFriend(MinaAddress);
        string lake = NewMediaId();
        string hills = NewMediaId();
        string gone = NewMediaId();
        _photoBytes[lake] = DemoImage(DemoPhotos[0].Photo);
        _photoBytes[hills] = DemoImage(DemoPhotos[1].Photo);

        Message Row(Friend friend, string direction, string text, long at, Attachment attachment) => new()
        {
            Id = NextId(),
            Address = friend.Contact.Address,
            Direction = direction,
            Text = text,
            AtMs = at,
            State = MessageStates.Delivered,
            Path = LanPath,
            PathKind = LanKind,
            Attachment = attachment,
        };

        var rows = new List<(Friend Friend, Message Row)>
        {
            (ali, Row(ali, Directions.In, "The lake this morning", now - 8 * Minute, DemoPhoto(lake, AttachmentStates.Ready, 0, true, "The lake this morning"))),
            (ali, Row(ali, Directions.Out, "", now - 7 * Minute, DemoPhoto(hills, AttachmentStates.Delivered, 1, true, ""))),
            (mina, Row(mina, Directions.In, "From last week", now - 5 * Hour, DemoPhoto(gone, AttachmentStates.Gone, 2, false, "From last week"))),
            (mina, Row(mina, Directions.In, "Mina sent a file. Update Raven to open it.", now - 4 * Hour,
                new Attachment { Kind = AttachmentKinds.File, State = AttachmentStates.NeedsUpdate })),
        };
        foreach ((Friend friend, Message row) in rows)
        {
            // A build with the gate shut keeps a friend's photo as it came and says who sent it;
            // one of yours is only the word (the engine's list words), never a friend's sentence.
            if (_photosOff && row.Attachment is { Kind: AttachmentKinds.Photo })
            {
                row.Attachment = new Attachment { Kind = AttachmentKinds.Photo, State = AttachmentStates.NeedsUpdate };
                row.Text = row.IsOutgoing ? "Photo" : $"{friend.Contact.Name} sent a photo. Update Raven to see it.";
            }
            friend.Messages.Add(row);
        }
        // Read before the demo, as Ali's question was: Mina's newest row of hers.
        mina.ReadUpTo = rows[^1].Row.Id;
    }

    /// <summary>The demo's photo from Ali (mediaDemo only): offered, then its bytes come in pieces, then it is ready.</summary>
    private void ScheduleMediaDemo(long t0)
    {
        if (!_mediaDemo) return;
        if (!_photosOff)
        {
            Friend ali = FindFriend(AliAddress);
            Schedule(t0 + 4000, t => PhotoIncoming(ali, DemoRightToLeftCaption, 2, t));
        }
        SchedulePictureDemo(t0);
    }

    private void PhotoIncoming(Friend friend, string caption, int demo, long t)
    {
        string aid = NewMediaId();
        var message = new Message
        {
            Id = NextId(),
            Address = friend.Contact.Address,
            Direction = Directions.In,
            Text = caption,
            AtMs = t,
            State = MessageStates.Delivered,
            Path = LanPath,
            PathKind = LanKind,
            Attachment = DemoPhoto(aid, AttachmentStates.Offered, demo, false, caption),
        };
        _photoBytes[aid] = DemoImage(DemoPhotos[demo].Photo);
        friend.Messages.Add(message);
        friend.Contact.LastContactMs = t;
        Emit(EventKinds.Incoming, t, e => e.Message = Clone(message));
        CountUnread(friend, t);
        ScheduleDownload(t + 1500, message.Id, aid);
    }

    /// <summary>A friend's photo comes in three pieces, then is ready.</summary>
    private void ScheduleDownload(long from, string messageId, string aid)
    {
        long[] parts = { 25, 60, 100 };
        for (int i = 0; i < parts.Length; i++)
        {
            long percent = parts[i];
            Schedule(from + 900 * i, t => PhotoProgress(messageId, aid, percent, t));
        }
    }

    private void PhotoProgress(string messageId, string aid, long percent, long t)
    {
        if (!TryFindMessage(messageId, out _, out Message? message) || message.Attachment is not Attachment a) return;
        if (a.State is AttachmentStates.Gone or AttachmentStates.Failed) return;
        bool mine = message.Direction == Directions.Out;
        a.BytesDone = a.Bytes * percent / 100;
        // Yours: every byte went, and the receipt makes it delivered.
        a.State = mine ? AttachmentStates.Sending : percent >= 100 ? AttachmentStates.Ready : AttachmentStates.Downloading;
        EmitAttachment(message, aid, t);
    }

    /// <summary>Your photo arrived whole and its receipt came: the row and the photo read delivered together (the receipt first).</summary>
    private void PhotoDelivered(string messageId, long t)
    {
        if (!TryFindMessage(messageId, out Friend? friend, out Message? message) || message.Attachment is not Attachment a) return;
        if (a.State == AttachmentStates.Failed) return;
        a.State = AttachmentStates.Delivered;
        a.BytesDone = a.Bytes;
        Deliver(friend, message, LanPath, 420, t);
        EmitAttachment(message, a.Id, t);
    }

    private void EmitAttachment(Message message, string aid, long t)
    {
        Attachment a = message.Attachment!;
        Emit(EventKinds.Attachment, t, e =>
        {
            e.Id = aid;
            e.MessageId = message.Id;
            e.Address = message.Address;
            e.State = a.State;
            e.Bytes = a.Bytes;
            e.BytesDone = a.BytesDone;
        });
    }

    private bool TryFindMessage(string id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Friend? friend,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Message? message)
    {
        foreach (Friend f in _friends)
        {
            Message? m = f.Messages.FirstOrDefault(x => x.Id == id);
            if (m is not null)
            {
                friend = f;
                message = m;
                return true;
            }
        }
        friend = null;
        message = null;
        return false;
    }

    private (Friend Friend, Message Row) RowWithAttachment(string id)
    {
        foreach (Friend f in _friends)
        {
            Message? m = f.Messages.FirstOrDefault(x => x.Attachment is not null && x.Attachment.Id.Length > 0 && x.Attachment.Id == id);
            if (m is not null) return (f, m);
        }
        throw new MockError(RavenErrorCodes.AttachmentGone, "This photo is no longer on this computer.", "mock: unknown attachment id");
    }

    private JsonNode PhotosDispatch(string op, JsonObject a)
    {
        RequireReady();
        if (op == RavenOps.AttachmentsCanSend) return CanSendPhotos(FindFriend(ReqString(a, "address")));
        if (_photosOff)
            throw new MockError(RavenErrorCodes.NotAvailableYet, Loc.Get("error.notAvailableYet"), $"mock: {op} with the photo gate shut");
        switch (op)
        {
            case RavenOps.AttachmentsStage:
                return Stage();
            case RavenOps.AttachmentsSend:
                return SendPhoto(a);
            case RavenOps.AttachmentsGet:
                return new JsonObject { ["attachment"] = ToNode(RowWithAttachment(ReqString(a, "id")).Row.Attachment) };
            case RavenOps.AttachmentsRead:
                return ReadPhoto(a);
            case RavenOps.AttachmentsDownload:
            {
                string id = ReqString(a, "id");
                Message row = RowWithAttachment(id).Row;
                if (row.Attachment!.State == AttachmentStates.Offered) ScheduleDownload(NowMs + 300, row.Id, id);
                return new JsonObject();
            }
            case RavenOps.AttachmentsCancel:
            {
                (Friend friend, Message row) = RowWithAttachment(ReqString(a, "id"));
                if (!PhotoRules.CanStop(row)) return new JsonObject();
                row.Attachment!.State = AttachmentStates.Failed;
                row.State = MessageStates.Failed;
                row.UntilMs = null;
                RecomputeWaiting(friend);
                Emit(EventKinds.State, NowMs, e => { e.Id = row.Id; e.State = row.State; });
                EmitAttachment(row, row.Attachment.Id, NowMs);
                return new JsonObject();
            }
            default:
                throw Bad($"{op} is not in the mock");
        }
    }

    private JsonObject CanSendPhotos(Friend friend)
    {
        string name = friend.Contact.Name;
        string? why = _photosOff ? Loc.Get("error.notAvailableYet")
            : friend.Contact.Blocked ? $"Unblock {name} to send photos"
            : !friend.Contact.Verified ? $"Verify {name} first to send photos"
            : null;
        JsonObject result = Obj(("photos", why is null), ("max_bytes", PhotoMaxBytes));
        if (why is not null) result["why"] = why;
        return result;
    }

    private JsonObject Stage()
    {
        if (_stageDir is null)
        {
            // One folder for this mock: tests run several mocks in one process at once.
            string dir = Path.GetFullPath(Path.Combine(Path.GetTempPath(),
                $"raven-mock-stage-{Environment.ProcessId}-{Guid.NewGuid():N}"));
            Directory.CreateDirectory(dir);
            _stageDir = dir;
            // The folder goes with the process (tests make many mocks; review W1, N1).
            AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteStage(dir);
        }
        string path = Path.Combine(_stageDir, "staged-" + (++_nextMediaId).ToString(System.Globalization.CultureInfo.InvariantCulture));
        File.WriteAllBytes(path, Array.Empty<byte>());
        return Obj(("path", path));
    }

    private static void DeleteStage(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Left for the system's own clean up of temporary files.
        }
    }

    private JsonObject SendPhoto(JsonObject a)
    {
        string path = ReqString(a, "path");
        // The staged file goes in every outcome, and only one of the mock's.
        bool inside = _stageDir is not null
            && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), _stageDir, StringComparison.Ordinal);
        if (!inside) throw Bad("path is not a staged file");
        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            bytes = Array.Empty<byte>();
        }
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Gone already, or not ours to delete.
        }

        Friend friend = FindFriend(ReqString(a, "address"));
        if (ReqString(a, "kind") != AttachmentKinds.Photo) throw Bad("kind must be photo");
        JsonObject verdict = CanSendPhotos(friend);
        if (verdict["why"] is JsonValue whyValue && whyValue.TryGetValue(out string? why))
            throw new MockError(RavenErrorCodes.BadRequest, why, "mock: photos refused");
        if (bytes.Length == 0 || bytes.Length > PhotoMaxBytes)
            throw new MockError(RavenErrorCodes.AttachmentTooBig, "This photo is too big to send.", "mock: more than 1,048,576 bytes");
        string preview = ReqString(a, "preview_b64");
        if (preview.Length == 0 || preview.Length > PreviewMaxB64) throw Bad("preview_b64 is empty or too long");
        string caption = OptString(a, "caption") ?? "";

        long now = NowMs;
        string aid = NewMediaId();
        var message = new Message
        {
            Id = NextId(),
            Address = friend.Contact.Address,
            Direction = Directions.Out,
            Text = caption,
            AtMs = now,
            State = MessageStates.Sending,
            Attempts = 1,
            Attachment = new Attachment
            {
                Id = aid,
                Kind = AttachmentKinds.Photo,
                State = AttachmentStates.Sending,
                Bytes = bytes.Length,
                BytesDone = 0,
                Width = OptInt(a, "width") ?? 0,
                Height = OptInt(a, "height") ?? 0,
                PreviewB64 = preview,
                Caption = caption,
            },
        };
        _photoBytes[aid] = bytes;
        friend.Messages.Add(message);
        Emit(EventKinds.SendStarted, now, e => e.Id = message.Id);
        string messageId = message.Id;
        Schedule(now + 700, t => PhotoProgress(messageId, aid, 40, t));
        Schedule(now + 1400, t => PhotoProgress(messageId, aid, 100, t));
        Schedule(now + 2300, t => PhotoDelivered(messageId, t));
        return new JsonObject { ["message"] = ToNode(message) };
    }

    private JsonObject ReadPhoto(JsonObject a)
    {
        string id = ReqString(a, "id");
        if (_lockedV2)
            throw new MockError(RavenErrorCodes.ProfileLocked, Loc.Get("error.profileLocked"), "mock: Raven is locked");
        Message row = RowWithAttachment(id).Row;
        bool mine = row.Direction == Directions.Out;
        if (!mine && row.Attachment!.State != AttachmentStates.Ready)
            throw new MockError(RavenErrorCodes.BadRequest, "This photo is not all here yet.", "mock: this photo is not all here yet");
        if (!_photoBytes.TryGetValue(id, out byte[]? bytes))
            throw new MockError(RavenErrorCodes.AttachmentGone, "This photo is no longer on this computer.", "mock: no bytes");
        long offset = OptLong(a, "offset") ?? 0;
        long length = OptLong(a, "length") ?? 0;
        if (offset < 0 || length < 0) throw Bad("offset and length are not negative");
        if (length > ReadPieceMaxBytes) throw Bad("length is at most 524,288");
        int start = (int)Math.Min(offset, bytes.Length);
        int end = (int)Math.Min(start + length, bytes.Length);
        return Obj(("bytes_b64", Convert.ToBase64String(bytes, start, end - start)), ("eof", end == bytes.Length));
    }
}
#endif
