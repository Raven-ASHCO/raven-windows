using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Raven.Windows.Core.Licences;
using Raven.Windows.Core.Presentation;
using Raven.Windows.Core.Text;
using Raven.Windows.Dialogs;
using Raven.Windows.Helpers;
using ButtonBase = Microsoft.UI.Xaml.Controls.Primitives.ButtonBase;
using Launcher = Windows.System.Launcher;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;

namespace Raven.Windows.Views;

/// <summary>
/// Settings &gt; About &gt; Open source licences (Show): a page of About, as on the iPhone, the Mac
/// and Linux. Raven's own licence and where its source is, then every piece of software of other
/// authors in the package, as its list has it (<see cref="LicenceFolder"/>: the engine's crates
/// and the Microsoft runtimes next to Raven.exe), with a search by name or licence. A piece opens
/// its texts in a sheet, so the list stays where it was. About comes back with the back button,
/// Alt+Left or About in the section list. The page slides in from the side (forward) and About
/// comes back from the other side.
/// </summary>
public sealed partial class SettingsPage
{
    /// <summary>The inner corners of a Calm group (RavenGroupRadius 14, less its 1 px border).</summary>
    private const double RowCorner = 13;

    /// <summary>The licence folder of this run (LicenceFolder.Find): without it About has no licences row.</summary>
    private readonly string? _licenceFolder = LicenceFolder.Find();
    private LicenceList? _licenceList;
    private bool _licenceListRead;
    private bool _onLicences;
    private string _licenceQuery = string.Empty;

    /// <summary>
    /// About's Show, or the licences page's back button: whichever page is shown. Going from one
    /// page to the other, the focused button goes with its page, and the focus moves to this one.
    /// </summary>
    private ButtonBase? _licenceButton;

    /// <summary>The licences page is shown (About's own page: the engine's answers do not change it).</summary>
    private bool OnLicencesPage => _onLicences && _current == SettingsSections.About;

    /// <summary>About's row: the licence of Raven and those of the software of other authors in it.</summary>
    private void LicencesItem(StackPanel group)
    {
        _licenceButton = null;
        if (_licenceFolder is null) return;
        var show = new Button { Content = Loc.Get("about.licences.show") };
        AutomationProperties.SetName(show, Loc.Get("about.licences.show") + ": " + Loc.Get("about.licences"));
        show.Click += (_, _) => OpenLicences();
        Item(group, Loc.Get("about.licences"), Loc.Get("about.licences.body"), show);
        _licenceButton = show;
    }

    /// <summary>Show: the page of open source licences, its list read the first time.</summary>
    private void OpenLicences()
    {
        if (_licenceFolder is null || _onLicences) return;
        if (!_licenceListRead)
        {
            _licenceList = LicenceFolder.Read(_licenceFolder);
            _licenceListRead = true;
        }
        _onLicences = true;
        // Show goes with About: the focus goes to the page's back button.
        SlideLicences(forward: true, refocus: true);
    }

    /// <summary>
    /// Back to About from the licences page. <paramref name="refocus"/>: the focused control went
    /// with the page (its back button, or Alt+Left in it), and the focus goes back to Show, where
    /// the person came from; About in the section list keeps it.
    /// </summary>
    private void CloseLicences(bool refocus)
    {
        if (!_onLicences) return;
        _onLicences = false;
        SlideLicences(forward: false, refocus);
    }

    private void SlideLicences(bool forward, bool refocus)
    {
        int direction = forward ? 1 : -1;
        Motion.PageOut(SectionHost, SectionShift, direction, () =>
        {
            Render(animate: false);
            SectionScroller.ChangeView(null, 0, null, disableAnimation: true);
            Motion.PageIn(SectionHost, SectionShift, direction);
            if (refocus) FocusLicenceButton();
        });
    }

    /// <summary>The button of the page just built takes the focus once it is in the window.</summary>
    private void FocusLicenceButton()
    {
        if (_licenceButton is not ButtonBase button) return;
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            button.Loaded -= OnLoaded;
            button.Focus(FocusState.Programmatic);
        }
        button.Loaded += OnLoaded;
    }

    /// <summary>The licences page; About when this run has no licence folder.</summary>
    private void LicencesSection(StackPanel page)
    {
        if (_licenceFolder is not string folder)
        {
            _onLicences = false;
            About(page);
            return;
        }

        // "‹ About": back to About (also Alt+Left).
        var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        line.Children.Add(new FontIcon { Glyph = "\uE76B", FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        line.Children.Add(new TextBlock { Text = Loc.Get("net.about"), VerticalAlignment = VerticalAlignment.Center });
        var back = new HyperlinkButton { Content = line, Padding = new Thickness(0, 2, 0, 2), Margin = new Thickness(0, 0, 0, 10) };
        ToolTipService.SetToolTip(back, Loc.Get("licences.back"));
        AutomationProperties.SetName(back, Loc.Get("licences.back"));
        // Only while the focus is on this page (the section list keeps its own keys).
        back.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu, ScopeOwner = page });
        back.Click += (_, _) => CloseLicences(refocus: true);
        page.Children.Add(back);
        _licenceButton = back;

        Heading(page, Loc.Get("about.licences"), Loc.Get("licences.intro"));

        // Raven itself: its licence, and where its source is.
        StackPanel raven = Group(page);
        Button own = Row(Loc.Get("app.name"), Loc.Get("licences.raven"), () => ShowLicenceTexts(LicenceSheet.Raven(folder)));
        own.CornerRadius = new CornerRadius(RowCorner, RowCorner, 0, 0);
        raven.Children.Add(own);
        var open = new Button { Content = Loc.Get("licences.source.open") + " ↗" };
        ToolTipService.SetToolTip(open, LicenceFolder.SourceUrl);
        AutomationProperties.SetName(open, Loc.Get("licences.source.open") + ": " + Loc.Get("licences.source"));
        open.Click += async (_, _) =>
        {
            try
            {
                await Launcher.LaunchUriAsync(new Uri(LicenceFolder.SourceUrl));
            }
            catch (Exception ex)
            {
                ShowError(ex);
            }
        };
        Item(raven, Loc.Get("licences.source"), Loc.Get("licences.source.body"), open);

        if (_licenceList is not LicenceList list) return;
        var search = new AutoSuggestBox
        {
            PlaceholderText = Loc.Get("licences.search"),
            QueryIcon = new SymbolIcon(Symbol.Find),
            Margin = new Thickness(0, 0, 0, 22),
        };
        AutomationProperties.SetName(search, Loc.Get("licences.search"));
        // Before the handler: a new render keeps what was typed.
        search.Text = _licenceQuery;
        page.Children.Add(search);
        TextBlock none = Ui.Text(Loc.Get("licences.none"), "RavenCaptionTextStyle");
        none.Margin = new Thickness(4, 0, 0, 22);
        page.Children.Add(none);
        var groups = new[]
        {
            new LicenceGroup(this, page, list, program: true),
            new LicenceGroup(this, page, list, program: false),
        };
        void Filter(string query)
        {
            // Both groups filter (no short circuit), then the note if neither found one.
            bool found = false;
            foreach (LicenceGroup g in groups) found |= g.Filter(query);
            none.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
        }
        Filter(_licenceQuery);
        search.TextChanged += (box, _) =>
        {
            _licenceQuery = box.Text ?? string.Empty;
            Filter(_licenceQuery);
        };
    }

    /// <summary>
    /// A row that opens texts: the name (and version) over its licence, the whole row a button,
    /// with an arrow at its end and a light tint under the pointer.
    /// </summary>
    private static Button Row(string title, string licence, Action open)
    {
        var texts = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        TextBlock name = Ui.Text(title, "RavenLabelWrapTextStyle");
        name.FontWeight = FontWeights.Medium;
        texts.Children.Add(name);
        if (licence.Length > 0) texts.Children.Add(Ui.Text(licence, "RavenCaptionTextStyle"));
        var arrow = new FontIcon { Glyph = "\uE76C", Style = Ui.Style("RavenRowArrowStyle") };
        AutomationProperties.SetAccessibilityView(arrow, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var grid = new Grid { ColumnSpacing = 12 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(arrow, 1);
        grid.Children.Add(texts);
        grid.Children.Add(arrow);
        var row = new Button { Style = Ui.Style("RavenRowButtonStyle"), Content = grid };
        AutomationProperties.SetName(row, licence.Length > 0 ? title + ", " + licence : title);
        row.Click += (_, _) => open();
        return row;
    }

    /// <summary>The texts of one piece, word for word, in a sheet (one at a time; Ui.ShowDialogAsync queues them).</summary>
    private void ShowLicenceTexts(LicenceSheet sheet)
    {
        if (XamlRoot is not XamlRoot root) return;
        _ = Ui.ShowDialogAsync(new LicenceTextsDialog(sheet), root);
    }

    /// <summary>One group of the list: its label (with the count the search leaves) over a card of its rows.</summary>
    private sealed class LicenceGroup
    {
        private readonly TextBlock _label;
        private readonly Border _card;
        private readonly List<(Border Line, Button Row, LicenceEntry Entry)> _rows = new();

        /// <summary>In the programs (else used to build them).</summary>
        private readonly bool _program;

        public LicenceGroup(SettingsPage owner, StackPanel page, LicenceList list, bool program)
        {
            _program = program;
            _label = Ui.Text(string.Empty, "RavenSectionLabelTextStyle");
            _label.Margin = new Thickness(4, 0, 0, 8);
            AutomationProperties.SetHeadingLevel(_label, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level2);
            var items = new StackPanel();
            _card = new Border { Style = Ui.Style("RavenGroupStyle"), Child = items };
            foreach (LicenceEntry entry in list.Entries.Where(e => e.InProgram == program))
            {
                LicenceEntry piece = entry;
                var line = new Border { Height = 1, Style = Ui.Style("RavenSeparatorStyle") };
                Button row = Row(piece.Title, piece.Licence, () => owner.ShowLicenceTexts(LicenceSheet.For(list, piece)));
                items.Children.Add(line);
                items.Children.Add(row);
                _rows.Add((line, row, piece));
            }
            page.Children.Add(_label);
            page.Children.Add(_card);
        }

        /// <summary>
        /// Shows the rows <paramref name="query"/> finds, with a line between two and the card's
        /// corners on the first and the last; false when it finds none, and the group hides.
        /// </summary>
        public bool Filter(string query)
        {
            int n = 0;
            Button? last = null;
            foreach ((Border line, Button row, LicenceEntry entry) in _rows)
            {
                bool found = entry.Matches(query);
                row.Visibility = found ? Visibility.Visible : Visibility.Collapsed;
                line.Visibility = found && n > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (!found) continue;
                row.CornerRadius = n == 0 ? new CornerRadius(RowCorner, RowCorner, 0, 0) : new CornerRadius(0);
                last = row;
                n++;
            }
            if (last is not null)
            {
                last.CornerRadius = n == 1 ? new CornerRadius(RowCorner) : new CornerRadius(0, 0, RowCorner, RowCorner);
            }
            _label.Text = Loc.Format(_program ? "licences.program" : "licences.build", ("n", n)).ToUpperInvariant();
            _label.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
            _card.Visibility = _label.Visibility;
            return n > 0;
        }
    }
}
