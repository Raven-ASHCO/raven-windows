using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;

namespace Raven.Windows.Tests;

/// <summary>Photos in a chat without WinUI, case for case as the Linux app's photos.rs tests them, then the cases of round W1.</summary>
[TestClass]
public sealed class PhotoRulesTests
{
    internal const string PhotoId = "0123456789abcdef0123456789abcdef";

    internal static Attachment Photo(string state) => new()
    {
        Id = PhotoId,
        Kind = AttachmentKinds.Photo,
        State = state,
        Bytes = 1_000,
        BytesDone = 250,
        Width = 1600,
        Height = 1200,
    };

    internal static Message Row(string direction, string state, Attachment? attachment, string text = "") => new()
    {
        Id = "1",
        Address = "friend",
        Direction = direction,
        Text = text,
        State = state,
        Attachment = attachment,
    };

    [TestMethod]
    public void WhatARowShows()
    {
        Assert.AreEqual(RowContent.Plain("hi"), RowContent.Of("hi", null, false));
        Attachment ready = Photo(AttachmentStates.Ready);
        Assert.AreEqual(RowContent.Photo("at the lake"), RowContent.Of("at the lake", ready, false));
        // Never an empty bubble: a row this version does not show.
        Attachment voice = Photo(AttachmentStates.NeedsUpdate);
        voice.Kind = AttachmentKinds.Voice;
        Assert.AreEqual(RowContent.Plain("Ali sent a voice message. Update Raven to hear it."),
            RowContent.Of("Ali sent a voice message. Update Raven to hear it.", voice, false));
        Assert.AreEqual(RowContent.Plain("Update Raven to see this message."), RowContent.Of("", voice, false));
        Attachment noId = Photo(AttachmentStates.Ready);
        noId.Id = "";
        Assert.AreEqual(RowContentKind.Text, RowContent.Of("x", noId, false).Kind);
        Assert.AreEqual(RowContentKind.Text, RowContent.Of("x", Photo("a_state_from_later"), true).Kind);
        Assert.AreEqual(RowContent.NoPhoto("No longer available", "cap"), RowContent.Of("cap", Photo(AttachmentStates.Gone), false));
        Assert.AreEqual(RowContent.NoPhoto("This photo could not be shown", ""), RowContent.Of("", Photo(AttachmentStates.Failed), false));
        // One of yours in a build that opens no photo: the engine's word, as a plain bubble.
        Assert.AreEqual(RowContent.Plain("Photo"), RowContent.Of("Photo", Photo(AttachmentStates.NeedsUpdate), true));
        // One of yours that was not sent still shows (with its status).
        Assert.AreEqual(RowContentKind.Photo, RowContent.Of("", Photo(AttachmentStates.Failed), true).Kind);
    }

    [TestMethod]
    public void WhatAScreenReaderSays()
    {
        Attachment coming = Photo(AttachmentStates.Downloading);
        Assert.AreEqual("Photo from Ali, at the lake, On its way, 25 percent",
            RowContent.Of("at the lake", coming, false).Spoken(coming, false, "Ali"));
        Attachment offered = Photo(AttachmentStates.Offered);
        Assert.AreEqual("Photo from Ali, On its way", RowContent.Of("", offered, false).Spoken(offered, false, "Ali"));
        Attachment sending = Photo(AttachmentStates.Sending);
        Assert.AreEqual("Your photo, Sending, 25 percent", RowContent.Of("", sending, true).Spoken(sending, true, ""));
        Attachment ready = Photo(AttachmentStates.Ready);
        Assert.AreEqual("Photo", RowContent.Of("", ready, false).Spoken(ready, false, ""));
        Attachment gone = Photo(AttachmentStates.Gone);
        Assert.AreEqual("Photo, No longer available, cap", RowContent.Of("cap", gone, false).Spoken(gone, false, "Ali"));
        Assert.AreEqual("Photo · cap", RowContent.Of("cap", ready, false).Quoted());
        Assert.AreEqual("Photo", RowContent.Of("", ready, false).Quoted());
        // The words of a row whose photo was refused, with its caption.
        Assert.AreEqual("This photo could not be shown · cap", RowContent.Refused("cap").Quoted());
        Assert.AreEqual("This photo could not be shown, cap", RowContent.Refused("cap").Spoken(ready, false, "Ali"));
    }

    [TestMethod]
    public void StatesProgressAndEvents()
    {
        Assert.IsTrue(PhotoRules.IsMoving(AttachmentStates.Offered));
        Assert.IsTrue(PhotoRules.IsMoving(AttachmentStates.Sending));
        Assert.IsFalse(PhotoRules.IsMoving(AttachmentStates.Ready));
        Assert.IsFalse(PhotoRules.IsMoving(AttachmentStates.Sent));
        Assert.IsTrue(PhotoRules.Readable(true, AttachmentStates.Sending));
        Assert.IsFalse(PhotoRules.Readable(false, AttachmentStates.Downloading));
        Assert.IsTrue(PhotoRules.Readable(false, AttachmentStates.Ready));
        Attachment a = Photo(AttachmentStates.Downloading);
        a.Bytes = 0;
        Assert.AreEqual(0.0, PhotoRules.Fraction(a));
        Message m = Row(Directions.Out, MessageStates.Sent, Photo(AttachmentStates.Failed));
        Assert.AreEqual(MessageStates.Failed, PhotoRules.ShownState(m));
        Message m2 = Row(Directions.Out, MessageStates.Sent, Photo(AttachmentStates.Failed));
        Assert.IsTrue(PhotoRules.ApplyEvent(m2, PhotoId, AttachmentStates.Delivered, 1_000, 1_000));
        Assert.AreEqual(AttachmentStates.Delivered, m2.Attachment!.State);
        Assert.AreEqual(MessageStates.Sent, PhotoRules.ShownState(m2));
        Assert.IsFalse(PhotoRules.ApplyEvent(m2, "another", AttachmentStates.Failed, 0, 0));
    }

    /// <summary>The spoken percent is rounded, half away from zero (the Linux review's L4), and never more than the bytes there are.</summary>
    [TestMethod]
    public void TheSpokenPercentIsRounded_AndAnEventFindsItsRow()
    {
        Attachment a = Photo(AttachmentStates.Downloading);
        a.BytesDone = 125;
        Assert.AreEqual(13, PhotoRules.Percent(a));
        a.BytesDone = 5;
        Assert.AreEqual(1, PhotoRules.Percent(a));
        a.BytesDone = 4;
        Assert.AreEqual(0, PhotoRules.Percent(a));
        Message m = Row(Directions.In, MessageStates.Delivered, Photo(AttachmentStates.Downloading));
        var e = new RavenEvent { Kind = EventKinds.Attachment, MessageId = "1", Id = PhotoId, State = AttachmentStates.Downloading, Bytes = 1_000, BytesDone = 5_000 };
        Assert.IsTrue(PhotoRules.ApplyEvent(m, e));
        Assert.AreEqual(1_000L, m.Attachment!.BytesDone, "never past its bytes");
        Assert.IsFalse(PhotoRules.ApplyEvent(m, new RavenEvent { Kind = EventKinds.Attachment, MessageId = "2", Id = PhotoId, State = AttachmentStates.Ready }));
        Assert.IsFalse(PhotoRules.ApplyEvent(m, new RavenEvent { Kind = EventKinds.Picture, MessageId = "1", Id = PhotoId, State = AttachmentStates.Ready }));
        Assert.IsFalse(PhotoRules.ApplyEvent(Row(Directions.In, MessageStates.Delivered, null), e), "a row without a photo");
    }

    [TestMethod]
    public void AFriendsPhotoIsCheckedBeforeAnyDecoder()
    {
        Assert.IsNotNull(PhotoRules.CheckPhoto(JpegFixtures.IphonePhoto, out _));
        Assert.IsNotNull(PhotoRules.CheckPhoto(JpegFixtures.Glycin, out _));
        Assert.IsNull(PhotoRules.CheckPhoto(JpegFixtures.Progressive, out _));
        Assert.IsNull(PhotoRules.CheckPhoto(new byte[] { 0xFF, 0xD8 }, out _));
        byte[] big = JpegFixtures.Glycin;
        Array.Resize(ref big, PhotoRules.PhotoMaxBytes + 1);
        Assert.IsNull(PhotoRules.CheckPhoto(big, out JpegProblem? problem));
        Assert.AreEqual(JpegProblem.TooManyBytes, problem);
        // The preview, as a row carries it.
        Attachment a = Photo(AttachmentStates.Offered);
        a.PreviewB64 = Convert.ToBase64String(JpegFixtures.IphonePreview);
        CollectionAssert.AreEqual(JpegFixtures.IphonePreview, PhotoRules.PreviewOf(a)?.ToArray());
        a.PreviewB64 = Convert.ToBase64String(JpegFixtures.Glycin);
        Assert.IsNull(PhotoRules.PreviewOf(a), "too long a preview is not decoded");
        a.PreviewB64 = "not base64 at all!";
        Assert.IsNull(PhotoRules.PreviewOf(a));
        CheckedJpeg shape = PhotoRules.CheckPhoto(JpegFixtures.IphonePhoto, out _)!;
        Assert.IsTrue(shape.DecodedMatches(1200, 1600));
        Assert.IsFalse(shape.DecodedMatches(1600, 1200));
    }

    [TestMethod]
    public void TheRoomAPhotoTakes()
    {
        Assert.AreEqual((264, 198), PhotoRules.BubbleSize(1600, 1200));
        Assert.AreEqual((255, 340), PhotoRules.BubbleSize(1200, 1600));
        // A panorama is cut at its edges; a tall strip too.
        Assert.AreEqual((264, 120), PhotoRules.BubbleSize(6000, 500));
        Assert.AreEqual((120, 340), PhotoRules.BubbleSize(300, 6000));
        // A small photo is not blown up past its pixels, its short side keeps 120.
        Assert.AreEqual((160, 120), PhotoRules.BubbleSize(40, 30));
        Assert.AreEqual((264, 198), PhotoRules.BubbleSize(0, 0));
        Assert.AreEqual((800, 600), PhotoRules.ViewerSize(1600, 1200, 800, 800));
        Assert.AreEqual((400, 300), PhotoRules.ViewerSize(400, 300, 800, 800));
        Assert.AreEqual((0, 0, 1600, 1200), PhotoRules.Cover(1600, 1200, 264, 198));
        Assert.AreEqual((2450, 0, 1100, 500), PhotoRules.Cover(6000, 500, 264, 120));
        Assert.AreEqual((0, 2575, 300, 850), PhotoRules.Cover(300, 6000, 120, 340));
        Assert.AreEqual((528, 396), PhotoRules.DecodeSize(1600, 1200, 264, 198, 2));
        Assert.AreEqual((200, 150), PhotoRules.DecodeSize(200, 150, 264, 198, 2));
        Assert.AreEqual(4L * 528 * 396, PhotoRules.PixelBytes(528, 396));
    }

    /// <summary>Only rows in sight read and decode their photo: the visible area and one visible area above and below it (the Linux app's cases).</summary>
    [TestMethod]
    public void InSightIsOneVisibleAreaAroundIt()
    {
        const double view = 600.0;
        Assert.IsTrue(PhotoRules.InSight(0, 300, view), "at the top");
        Assert.IsTrue(PhotoRules.InSight(500, 900, view), "half in");
        Assert.IsTrue(PhotoRules.InSight(-900, -600, view), "just within, above");
        Assert.IsTrue(PhotoRules.InSight(1_200, 1_500, view), "just within, below");
        Assert.IsFalse(PhotoRules.InSight(-1_000, -601, view), "above it");
        Assert.IsFalse(PhotoRules.InSight(1_201, 1_600, view), "below it");
        Assert.IsFalse(PhotoRules.InSight(0, 0, view), "not laid out yet");
        Assert.IsFalse(PhotoRules.InSight(0, 300, 0), "no visible area");
        Assert.AreEqual(150, PhotoRules.SightWaitMs);
    }

    /// <summary>
    /// A photo's window stays within its screen less the screen room (the Linux app's cases), and
    /// the viewer on a 1366 by 768 laptop (a work area 728 points tall above the taskbar) keeps its
    /// buttons on the screen at every text size, with a photo no smaller than its least room.
    /// </summary>
    [TestMethod]
    public void TheViewerFitsALaptopScreenWithLargeText()
    {
        Assert.AreEqual((900, 656), PhotoRules.PhotoWindow((900, 980), (1366, 768)));
        Assert.AreEqual((600, 500), PhotoRules.PhotoWindow((600, 500), (1366, 768)));
        Assert.AreEqual((600, 500), PhotoRules.PhotoWindow((600, 500), null));

        (int Width, int Height) laptop = (1366, 728);
        foreach (double text in new[] { 1.0, 1.5, 2.25 })
        {
            (int width, int height) = PhotoRules.ViewerWindow(4_096, 4_096, caption: true, text, laptop);
            Assert.IsTrue(height <= laptop.Height - PhotoRules.ScreenRoomHeight, $"text {text}: {height} tall");
            Assert.IsTrue(width <= laptop.Width - PhotoRules.ScreenRoomWidth, $"text {text}: {width} wide");
            int photo = height - PhotoRules.ViewerChrome(caption: true, text).Height;
            Assert.IsTrue(photo >= PhotoRules.PhotoLeast, $"text {text}: the photo has {photo}");
        }
        Assert.AreEqual((613, 616), PhotoRules.ViewerWindow(1_600, 1_200, caption: false, 1.0, laptop));
        // A small photo is shown at its own pixels; without a screen, as it asks.
        Assert.AreEqual((448, 492), PhotoRules.ViewerWindow(400, 300, caption: false, 1.0, laptop));
        Assert.AreEqual((448, 624), PhotoRules.ViewerWindow(400, 300, caption: true, 1.0, null));
        // Never narrower than its title and buttons need.
        Assert.AreEqual(PhotoRules.ViewerLeastWidth, PhotoRules.ViewerWindow(100, 2_000, caption: false, 1.0, laptop).Width);
    }

    [TestMethod]
    public void Captions()
    {
        Assert.AreEqual("hello", PhotoRules.Caption("  hello \n"));
        string longCaption = new('é', 1_500);
        string cut = PhotoRules.CaptionFitted(longCaption);
        Assert.IsTrue(Encoding.UTF8.GetByteCount(cut) <= PhotoRules.CaptionBytes);
        Assert.AreEqual(1_000, cut.Length);
        // A character outside the first plane is never cut in two.
        string faces = string.Concat(Enumerable.Repeat("\U0001F600", 600));
        string fitted = PhotoRules.CaptionFitted(faces);
        Assert.AreEqual(500 * 2, fitted.Length);
        Assert.IsFalse(char.IsHighSurrogate(fitted[^1]));
        Assert.IsTrue(PhotoRules.RightToLeft("سلام"));
        Assert.IsTrue(PhotoRules.RightToLeft("12 שלום"));
        Assert.IsFalse(PhotoRules.RightToLeft("hello س"));
        Assert.IsFalse(PhotoRules.RightToLeft("123"));
        // The demo's right to left caption.
        Assert.IsTrue(PhotoRules.RightToLeft("غروب الشمس"));
    }

    [TestMethod]
    public void MemoryKeepsTheNewestWithinItsLimit()
    {
        var m = new PhotoMemory<uint>(100);
        Assert.AreEqual(0, m.Insert("a", 1, 40).Count);
        Assert.AreEqual(0, m.Insert("b", 2, 40).Count);
        Assert.IsTrue(m.TryGet("a", out uint a));
        Assert.AreEqual(1u, a); // a is now the newest
        CollectionAssert.AreEqual(new[] { "b" }, m.Insert("c", 3, 40).ToArray());
        Assert.IsTrue(m.Contains("a") && m.Contains("c") && !m.Contains("b"));
        Assert.AreEqual(80L, m.Used);
        Assert.AreEqual(0, m.Insert("huge", 9, 101).Count);
        Assert.IsFalse(m.Contains("huge"));
        m.Insert("a", 4, 10);
        Assert.AreEqual(50L, m.Used);
        m.KeepOnly(new HashSet<string> { "a", "never here" }); // another chat was cleared
        Assert.IsTrue(m.Contains("a") && !m.Contains("c"));
        Assert.AreEqual(10L, m.Used);
        m.Clear();
        Assert.AreEqual(0, m.Count);
        Assert.AreEqual(0L, m.Used);
    }

    [TestMethod]
    public void HowAPhotoToSendIsMade()
    {
        Assert.AreEqual(PhotoRules.PhotoMaxBytes, PhotoRules.SendLimit(0));
        Assert.AreEqual(500_000, PhotoRules.SendLimit(500_000));
        Assert.AreEqual(PhotoRules.PhotoMaxBytes, PhotoRules.SendLimit(5_000_000));
        Assert.AreEqual((1600, 1200), PhotoRules.FitLongSide(4032, 3024, 1600));
        Assert.AreEqual((1200, 1600), PhotoRules.FitLongSide(3024, 4032, 1600));
        Assert.AreEqual((800, 600), PhotoRules.FitLongSide(800, 600, 1600));
        Assert.IsTrue(PhotoRules.SendSteps.All(s => s.Side <= 1_600 && s.Quality <= 80));
        Assert.IsTrue(PhotoRules.Sendable(JpegFixtures.IphonePhoto, PhotoRules.PhotoMaxBytes));
        Assert.IsFalse(PhotoRules.Sendable(JpegFixtures.IphonePhoto, 100_000));
        Assert.IsTrue(PhotoRules.SendablePreview(JpegFixtures.IphonePreview));
        Assert.IsFalse(PhotoRules.Sendable(JpegFixtures.Progressive, PhotoRules.PhotoMaxBytes));
    }

    [TestMethod]
    public void OneWebAddressIsNoTextToPaste()
    {
        Assert.IsTrue(PhotoRules.SingleLink("https://example.org/a.png"));
        Assert.IsTrue(PhotoRules.SingleLink("  http://example.org/a.png\n"));
        Assert.IsFalse(PhotoRules.SingleLink("see https://example.org"));
        Assert.IsFalse(PhotoRules.SingleLink("ftp://example.org/a.png"));
        Assert.IsFalse(PhotoRules.SingleLink(""));
    }

    /// <summary>Only a file on this computer's own drives is read for a photo: a link, a network place or a file with no path is never fetched.</summary>
    [TestMethod]
    public void OnlyAFileOnThisComputerIsRead()
    {
        Assert.IsTrue(PhotoRules.LocalFile(@"C:\Users\Someone\Pictures\a.png"));
        Assert.IsTrue(PhotoRules.LocalFile("d:/photos/a.jpg"));
        Assert.IsFalse(PhotoRules.LocalFile(""), "a file a program streams in has no path");
        Assert.IsFalse(PhotoRules.LocalFile(null));
        Assert.IsFalse(PhotoRules.LocalFile(@"\\server\share\a.png"), "a network place");
        Assert.IsFalse(PhotoRules.LocalFile(@"\\example.org@SSL\DavWWWRoot\a.png"), "a web folder");
        Assert.IsFalse(PhotoRules.LocalFile(@"\\?\C:\a.png"), "a device path");
        Assert.IsFalse(PhotoRules.LocalFile("https://example.org/a.png"));
        Assert.IsFalse(PhotoRules.LocalFile("a.png"), "not a full path");

        Assert.IsTrue(PhotoRules.IsPhotoName("IMG_0001.JPG"));
        Assert.IsTrue(PhotoRules.IsPhotoName("scan.tiff"));
        Assert.IsTrue(PhotoRules.IsPhotoName("phone.heic"));
        Assert.IsFalse(PhotoRules.IsPhotoName("notes.txt"));
        Assert.IsFalse(PhotoRules.IsPhotoName("png"));
        Assert.IsFalse(PhotoRules.IsPhotoName(null));
    }

    /// <summary>
    /// A picture stands upright as its EXIF orientation says: each value as a mirror (left to right)
    /// and then a clockwise turn, applied here to a 3 by 2 grid of numbers and compared with what the
    /// orientation means (as Pillow's exif_transpose reads it).
    /// </summary>
    [TestMethod]
    public void EachOrientationStandsUpright()
    {
        int[,] stored = { { 1, 2, 3 }, { 4, 5, 6 } };
        var meant = new Dictionary<int, int[,]>
        {
            [1] = stored,
            [2] = new[,] { { 3, 2, 1 }, { 6, 5, 4 } },
            [3] = new[,] { { 6, 5, 4 }, { 3, 2, 1 } },
            [4] = new[,] { { 4, 5, 6 }, { 1, 2, 3 } },
            [5] = new[,] { { 1, 4 }, { 2, 5 }, { 3, 6 } },
            [6] = new[,] { { 4, 1 }, { 5, 2 }, { 6, 3 } },
            [7] = new[,] { { 6, 3 }, { 5, 2 }, { 4, 1 } },
            [8] = new[,] { { 3, 6 }, { 2, 5 }, { 1, 4 } },
        };
        foreach ((int exif, int[,] want) in meant)
        {
            (int degrees, bool mirror) = PhotoRules.Orientation(exif);
            int[,] grid = mirror ? Mirror(stored) : stored;
            for (int turn = 0; turn < degrees; turn += 90) grid = TurnClockwise(grid);
            Assert.AreEqual(want.GetLength(0), grid.GetLength(0), $"orientation {exif}: rows");
            CollectionAssert.AreEqual(want, grid, $"orientation {exif}");
        }
        Assert.AreEqual((0, false), PhotoRules.Orientation(0));
        Assert.AreEqual((0, false), PhotoRules.Orientation(9));
    }

    /// <summary>The pixels under Move and zoom's round window stand as the grids above, row after row.</summary>
    [TestMethod]
    public void ThePixelsStandUprightAsEachOrientationSays()
    {
        int[] stored = { 1, 2, 3, 4, 5, 6 }; // 3 wide, 2 high
        var meant = new Dictionary<int, (int Width, int Height, int[] Pixels)>
        {
            [1] = (3, 2, new[] { 1, 2, 3, 4, 5, 6 }),
            [2] = (3, 2, new[] { 3, 2, 1, 6, 5, 4 }),
            [3] = (3, 2, new[] { 6, 5, 4, 3, 2, 1 }),
            [4] = (3, 2, new[] { 4, 5, 6, 1, 2, 3 }),
            [5] = (2, 3, new[] { 1, 4, 2, 5, 3, 6 }),
            [6] = (2, 3, new[] { 4, 1, 5, 2, 6, 3 }),
            [7] = (2, 3, new[] { 6, 3, 5, 2, 4, 1 }),
            [8] = (2, 3, new[] { 3, 6, 2, 5, 1, 4 }),
        };
        foreach ((int exif, (int Width, int Height, int[] Pixels) want) in meant)
        {
            (int degrees, bool mirror) = PhotoRules.Orientation(exif);
            int[] upright = PhotoRules.StandUpright<int>(stored, 3, 2, degrees, mirror, out int width, out int height);
            Assert.AreEqual((want.Width, want.Height), (width, height), $"orientation {exif}: sides");
            CollectionAssert.AreEqual(want.Pixels, upright, $"orientation {exif}");
        }
        Assert.ThrowsExactly<ArgumentException>(() => PhotoRules.StandUpright<int>(stored, 2, 2, 0, false, out _, out _));
    }

    private static int[,] Mirror(int[,] g)
    {
        int rows = g.GetLength(0), cols = g.GetLength(1);
        var m = new int[rows, cols];
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) m[r, c] = g[r, cols - 1 - c];
        return m;
    }

    private static int[,] TurnClockwise(int[,] g)
    {
        int rows = g.GetLength(0), cols = g.GetLength(1);
        var t = new int[cols, rows];
        for (int r = 0; r < rows; r++) for (int c = 0; c < cols; c++) t[c, rows - 1 - r] = g[r, c];
        return t;
    }

    /// <summary>The engine's reason why no photo can go reads as a sentence (the Linux app's cases).</summary>
    [TestMethod]
    public void TheEnginesReasonIsASentence()
    {
        Assert.AreEqual("Verify Sam first to send photos.", PhotoRules.AsSentence("Verify Sam first to send photos"));
        Assert.AreEqual("Too big.", PhotoRules.AsSentence("Too big. "));
        Assert.AreEqual("Really?", PhotoRules.AsSentence("Really?"));
        Assert.AreEqual("", PhotoRules.AsSentence(" "));
        Assert.AreEqual("", PhotoRules.AsSentence(null));
    }
}
