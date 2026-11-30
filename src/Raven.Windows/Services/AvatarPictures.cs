using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Raven.Windows.Controls;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Helpers;

namespace Raven.Windows.Services;

/// <summary>
/// The pictures in the avatars (API.md, "Your picture"): a friend's, only while the engine's row
/// carries their member (verified, not blocked: PictureRules.MemberOf), and yours once you set one.
/// A friend's preview comes first (picture.read with preview, shown soft), then the picture once
/// ready. Both pass the strict check first (CheckPreview, CheckPicture) and only the JPEG decoder
/// sees them, the picture at most 192 px a side; a picture the check or the decoder refuses leaves
/// the letter and is not read again for that seq. What an avatar shows is what the memory holds
/// (MediaKeeper.Pictures, its limit counting the previews too): what it lets go of goes from every
/// avatar that showed it. A lock (MediaKeeper.Dropped) leaves only letters. UI thread only.
/// </summary>
public sealed class AvatarPictures
{
    private readonly RavenSession _session;
    /// <summary>Each avatar showing a picture, and whose (which seq, and whether its bytes were ready).</summary>
    private readonly Dictionary<Avatar, (PictureOwner Owner, long Seq, bool Ready)> _shown = new();
    /// <summary>The avatars that stand for you: they follow your picture.</summary>
    private readonly HashSet<Avatar> _mine = new();
    /// <summary>The pictures (and previews) being read now: each once at a time.</summary>
    private readonly HashSet<(PictureOwner Owner, long Seq, bool Preview)> _reading = new();
    private PictureMine? _myPicture;

    public AvatarPictures(RavenSession session)
    {
        _session = session;
        session.Media.Dropped += DropAll;
        // Your picture as Settings knows it (picture.mine, the picture_mine event, a picture just set or removed).
        session.Picture.Changed += () =>
        {
            if (session.Picture.Mine is PictureMine mine) SetMine(mine);
        };
    }

    /// <summary>
    /// <paramref name="avatar"/> stands for <paramref name="owner"/>, whose member is
    /// <paramref name="member"/> (null: the letter). Its picture is read when this avatar shows a
    /// new one, or one whose bytes just became ready; a picture the memory let go of comes back
    /// when its avatar is shown anew.
    /// </summary>
    public void Show(Avatar avatar, PictureOwner owner, ContactPicture? member)
    {
        if (member is null || _session.Media.IsLocked)
        {
            // The letter (an avatar that stands for you keeps following your picture).
            _shown.Remove(avatar);
            avatar.SetPicture(null);
            return;
        }
        bool ready = member.State == PictureStates.Ready;
        bool fresh = !_shown.TryGetValue(avatar, out (PictureOwner Owner, long Seq, bool Ready) before) || before != (owner, member.Seq, ready);
        _shown[avatar] = (owner, member.Seq, ready);
        Apply(avatar, owner, member.Seq);
        if (fresh) _ = ReadAsync(owner, member);
    }

    /// <summary>A friend's avatar: their picture while their row carries it.</summary>
    public void ShowFriend(Avatar avatar, Contact contact) => Show(avatar, PictureOwner.Friend(contact.Address), PictureRules.MemberOf(contact));

    /// <summary>An avatar that stands for you: your picture once you set one, now and when it changes.</summary>
    public void ShowMine(Avatar avatar)
    {
        _mine.Add(avatar);
        Show(avatar, PictureOwner.Me, _myPicture is null ? null : PictureRules.MyMember(_myPicture));
    }

    /// <summary>picture.mine or the picture_mine event (through RavenSession.Picture): your avatars follow.</summary>
    public void SetMine(PictureMine mine)
    {
        if (_session.Media.IsLocked) return;
        _myPicture = mine;
        ContactPicture? member = PictureRules.MyMember(mine);
        foreach (Avatar avatar in _mine) Show(avatar, PictureOwner.Me, member);
    }

    /// <summary>The avatar is gone: it holds no picture, and follows none.</summary>
    public void Forget(Avatar avatar)
    {
        _shown.Remove(avatar);
        _mine.Remove(avatar);
        avatar.SetPicture(null);
    }

    /// <summary>
    /// Only these members stay in the memory (the friends' rows as the engine gave them, and
    /// yours): a friend no longer verified, blocked or removed takes their picture with them.
    /// </summary>
    public void KeepOnly(IEnumerable<Contact> contacts)
    {
        var members = new Dictionary<PictureOwner, long>();
        foreach (Contact c in contacts)
        {
            if (PictureRules.MemberOf(c) is ContactPicture m) members[PictureOwner.Friend(c.Address)] = m.Seq;
        }
        if (_myPicture is not null && PictureRules.MyMember(_myPicture) is ContactPicture mine) members[PictureOwner.Me] = mine.Seq;
        _session.Media.Pictures.Keep(members);
    }

    /// <summary>A lock (the keeper dropped every picture already): every avatar shows its letter, and nothing is known until the next unlock.</summary>
    private void DropAll()
    {
        foreach (Avatar avatar in _shown.Keys) avatar.SetPicture(null);
        _shown.Clear();
        _mine.Clear();
        _reading.Clear();
        _myPicture = null;
    }

    /// <summary>The avatar shows what the memory holds for this picture: the picture, else its preview, else the letter.</summary>
    private void Apply(Avatar avatar, PictureOwner owner, long seq)
    {
        PictureStore<ImageSource> store = _session.Media.Pictures;
        if (store.IsRefused(owner, seq))
        {
            avatar.SetPicture(null);
        }
        else if (store.TryImage(owner, seq, out ImageSource? image) && image is not null)
        {
            store.Seen(owner);
            avatar.SetPicture(image);
        }
        else if (store.TryPreview(owner, seq, out ImageSource? preview) && preview is not null)
        {
            avatar.SetPicture(preview);
        }
        else
        {
            avatar.SetPicture(null);
        }
    }

    /// <summary>Every avatar that shows this owner's picture shows what the memory holds now.</summary>
    private void Refresh(PictureOwner owner)
    {
        foreach (KeyValuePair<Avatar, (PictureOwner Owner, long Seq, bool Ready)> pair in _shown)
        {
            if (pair.Value.Owner == owner) Apply(pair.Key, owner, pair.Value.Seq);
        }
    }

    /// <summary>A friend's preview first (while their picture is only announced or still to read), then the picture once ready.</summary>
    private async Task ReadAsync(PictureOwner owner, ContactPicture member)
    {
        MediaKeeper<ImageSource> media = _session.Media;
        long generation = media.Generation;
        long seq = member.Seq;
        if (media.Pictures.IsRefused(owner, seq)) return;
        if (!owner.IsMe && !media.Pictures.TryPreview(owner, seq, out _)) await ReadPreviewAsync(owner, seq, generation);
        if (!media.StillCurrent(generation)) return; // locked meanwhile: the picture is not asked for
        if (member.State != PictureStates.Ready || media.Pictures.TryImage(owner, seq, out _)) return;
        if (!_reading.Add((owner, seq, false))) return;
        try
        {
            byte[] bytes = await _session.Engine.PictureReadAsync(owner.Address);
            if (!media.StillCurrent(generation)) return;
            CheckedJpeg? jpeg = PictureRules.CheckPicture(bytes, out _);
            if (jpeg is null)
            {
                Refuse(owner, seq);
                return;
            }
            int side = Math.Min(PictureRules.AvatarSide, jpeg.Shape.Width);
            Pixels.Shown? shown = await Pixels.JpegAsync(jpeg, side, side);
            if (!media.StillCurrent(generation)) return;
            if (shown is null)
            {
                Refuse(owner, seq);
                return;
            }
            if (!media.KeepPicture(shown.Source, owner, seq, side, shown.Cost, generation, out IReadOnlyList<PictureOwner> gone)) return;
            foreach (PictureOwner other in gone) Refresh(other);
            Refresh(owner);
        }
        catch (RavenException ex) when (ex.Code == RavenErrorCodes.PictureBad)
        {
            if (media.StillCurrent(generation)) Refuse(owner, seq);
        }
        catch (Exception ex)
        {
            // Not readable now (not verified any more, the engine busy, a lock): the letter stays.
            Debug.WriteLine("Raven: picture.read: " + ex.Message);
        }
        finally
        {
            _reading.Remove((owner, seq, false));
        }
    }

    private async Task ReadPreviewAsync(PictureOwner owner, long seq, long generation)
    {
        if (!_reading.Add((owner, seq, true))) return;
        MediaKeeper<ImageSource> media = _session.Media;
        try
        {
            byte[] bytes = await _session.Engine.PictureReadAsync(owner.Address, preview: true);
            if (!media.StillCurrent(generation)) return;
            if (PictureRules.CheckPreview(bytes, out _) is not CheckedJpeg preview) return;
            Pixels.Shown? shown = await Pixels.JpegAsync(preview, preview.Shape.Width, preview.Shape.Height);
            if (shown is null || !media.KeepPicturePreview(shown.Source, owner, seq, shown.Cost, generation)) return;
            Refresh(owner);
        }
        catch (Exception ex)
        {
            // No preview: the picture itself, or the letter.
            Debug.WriteLine("Raven: picture.read preview: " + ex.Message);
        }
        finally
        {
            _reading.Remove((owner, seq, true));
        }
    }

    /// <summary>Its bytes are no picture Raven shows: the letter, and it is not read again for this seq.</summary>
    private void Refuse(PictureOwner owner, long seq)
    {
        _session.Media.Pictures.Refuse(owner, seq);
        Refresh(owner);
    }
}
