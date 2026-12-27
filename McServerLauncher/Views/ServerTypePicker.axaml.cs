using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using FluentIcons.Avalonia;
using FluentIcons.Common;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Views;

/// <summary>
/// Picking the server type as a grid of cards rather than a drop-down of bare names.
/// </summary>
/// <remarks>
/// <para>
/// The drop-down said "Paper", "Fabric", "NeoForge" and nothing else. Which of those take plugins,
/// which take mods, and which can be joined from Bedrock were all invisible — and the last one in
/// particular is not a detail: picking a mod loader and finding out weeks later that Bedrock
/// players cannot reach it costs an evening.
/// </para>
/// <para>
/// Built in code from <see cref="ServerTypeCatalog"/>, so adding a type is a row in that table and
/// nothing else. Each card is a <see cref="RadioButton"/> underneath: keyboard navigation, screen
/// readers and single-selection all come from the framework rather than being re-implemented.
/// </para>
/// </remarks>
public partial class ServerTypePicker : UserControl
{
    private readonly Dictionary<ServerType, RadioButton> _cards = new();
    private readonly string _groupName = "types-" + Guid.NewGuid().ToString("N");

    /// <summary>Raised when the user picks a different type.</summary>
    public event EventHandler? SelectionChanged;

    public ServerTypePicker()
    {
        InitializeComponent();
        Build(ServerTypeCatalog.All);
    }

    /// <summary>
    /// The type currently picked. Setting it moves the selection without raising the event.
    /// </summary>
    /// <remarks>
    /// Tracked in a field rather than read back from whichever card is checked. Reading the cards
    /// made this one selection behind: a RadioButton raises its own "checked" before its siblings
    /// are cleared, so during the event both the old and the new card were checked and the answer
    /// came from whichever happened to come first. Everything that reacts to the change — the
    /// crossplay options, the path warning, the conversion warning — was reading the type the user
    /// had just moved away from, which looks exactly like the change not taking effect.
    /// </remarks>
    public ServerType SelectedType
    {
        get => _selected;
        set
        {
            if (!_cards.TryGetValue(value, out var card)) return;
            _suppress = true;
            _selected = value;
            card.IsChecked = true;
            _suppress = false;
        }
    }

    private ServerType _selected;
    private bool _suppress;

    /// <summary>
    /// Limits the picker to a subset, for the dialog that changes an existing server's type.
    /// </summary>
    public void Restrict(IEnumerable<ServerType> types)
    {
        var allowed = new HashSet<ServerType>(types);
        Build(ServerTypeCatalog.All.Where(e => allowed.Contains(e.Type)));
    }

    private void Build(IEnumerable<ServerTypeCatalog.Entry> entries)
    {
        CardsPanel.Children.Clear();
        BedrockCards.Children.Clear();
        _cards.Clear();

        foreach (var entry in entries)
        {
            var card = MakeCard(entry);
            _cards[entry.Type] = card;
            // By edition, because it is the first thing to get right: a phone cannot join a Java
            // server, nor a computer's Java Edition a Bedrock one.
            (ServerTypeCatalog.IsBedrock(entry.Type) ? BedrockCards : CardsPanel).Children.Add(card);
        }
        BedrockHeader.IsVisible = BedrockCards.IsVisible = BedrockCards.Children.Count > 0;
        JavaHeader.IsVisible = CardsPanel.Children.Count > 0;

        if (_cards.Count > 0 && _cards.Values.All(c => c.IsChecked != true))
            SelectedType = _cards.Keys.First();
    }

    private RadioButton MakeCard(ServerTypeCatalog.Entry entry)
    {
        var accent = new ImmutableSolidColorBrush(Color.Parse(entry.BadgeColor));

        var card = new RadioButton
        {
            GroupName = _groupName,
            Content = CardContent(entry, accent),
            // The enum value itself, never its name as a string. Nothing in the app reads it back
            // — the picker keeps its own dictionary — but it is how the tests identify a card,
            // and it is the obvious place to look for a card's identity when debugging.
            Tag = entry.Type,
            Theme = (ControlTheme?)Resources["TypeCardTheme"],
            // Wide enough for the logo beside the text; the height stays, so the rows still line up.
            Width = 212,
            // One height for every card, so the rows line up. Left to fit their content they came
            // out at three different heights and the grid read as broken rather than compact.
            Height = 104,
            Margin = new Avalonia.Thickness(0, 0, 8, 8),
            VerticalContentAlignment = VerticalAlignment.Top
        };
        ToolTip.SetTip(card, CardTip(entry));

        Paint(card, accent, picked: false);
        card.IsCheckedChanged += (_, _) =>
        {
            Paint(card, accent, picked: card.IsChecked == true);
            if (card.IsChecked != true) return;

            // Before the event, so every handler sees the type that was just picked.
            _selected = entry.Type;
            if (!_suppress) SelectionChanged?.Invoke(this, EventArgs.Empty);
        };

        return card;
    }

    /// <summary>What a card shows: the type's logo, then its name, one line about it and its badges.</summary>
    private static Control CardContent(ServerTypeCatalog.Entry entry, IBrush accent)
    {
        var content = new StackPanel { Spacing = 3 };
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("36,*"), ColumnSpacing = 10 };
        if (ServerTypeLogos.For(entry.Type) is { } logo)
        {
            var image = new Image
            {
                Source = logo,
                Width = 36,
                Height = 36,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Avalonia.Thickness(0, 2, 0, 0),
            };
            if (ServerTypeLogos.IsPixelArt(entry.Type))
                RenderOptions.SetBitmapInterpolationMode(image, Avalonia.Media.Imaging.BitmapInterpolationMode.None);
            row.Children.Add(image);
        }
        Grid.SetColumn(content, 1);
        row.Children.Add(content);
        content.Children.Add(new TextBlock
        {
            Text = entry.DisplayName,
            FontWeight = FontWeight.SemiBold,
            FontSize = 14
        });
        content.Children.Add(new TextBlock
        {
            Text = Localizer.Get(entry.DescriptionKey),
            FontSize = 11,
            Opacity = 0.65,
            TextWrapping = TextWrapping.Wrap,
        });

        var badges = CardBadges(entry, accent);
        if (badges.Children.Count > 0) content.Children.Add(badges);
        return row;
    }

    private static StackPanel CardBadges(ServerTypeCatalog.Entry entry, IBrush accent)
    {
        var badges = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
        if (entry.Family != ServerFamily.None)
            badges.Children.Add(Badge(
                ServerTypeCatalog.FamilyLabel(entry.Family),
                accent,
                ServerTypeCatalog.FamilyIcon(entry.Family)));

        if (ServerTypeCatalog.IsBedrock(entry.Type))
        {
            badges.Children.Add(Badge(Localizer.Get("Badge_Official"), accent));
            badges.Children.Add(Badge(Localizer.Get("Badge_Packs"), accent));
        }

        // The badge this whole picker exists for: which types a phone or console can actually reach.
        // Two badges, not one, because "it works" and "it connects and then the mods decide" are
        // different promises and only one of them is safe to make in blue.
        if (entry.Crossplay != CrossplayLevel.None)
        {
            var full = entry.Crossplay == CrossplayLevel.Full;
            badges.Children.Add(Badge(
                Localizer.Get(full ? "Badge_Bedrock" : "Badge_BedrockPartial"),
                new ImmutableSolidColorBrush(Color.Parse(full ? "#3E7FB0" : "#B07A2B"))));
        }

        // Amber, the same one "partial" uses: both say "read the small print before you rely on this".
        if (entry.Experimental)
            badges.Children.Add(Badge(Localizer.Get("Badge_Experimental"),
                new ImmutableSolidColorBrush(Color.Parse("#B07A2B")), Icon.Beaker));
        return badges;
    }

    /// <summary>The card has room for a badge, not for the caveat behind it. The tooltip carries the rest.</summary>
    private static string CardTip(ServerTypeCatalog.Entry entry)
    {
        var tip = Localizer.Get(entry.DescriptionKey);
        if (entry.Crossplay == CrossplayLevel.Partial)
            tip += "\n\n" + Localizer.Get("Crossplay_PartialNote");
        if (entry.Experimental)
            tip += "\n\n" + Localizer.Get(ServerTypeCatalog.ExperimentalNoteKey(entry.Type));
        return tip;
    }

    /// <summary>
    /// Colours a card for its state, in its own type's accent rather than one shared highlight.
    /// </summary>
    /// <remarks>
    /// Deliberately grey and translucent rather than named theme colours: the same two values have
    /// to stay legible on a light and a dark background, and a fixed pair of neutrals does that
    /// without a resource lookup that could be missing in either theme.
    /// </remarks>
    private static void Paint(RadioButton card, IBrush accent, bool picked)
    {
        // The picked card's edge is a pixel thicker; the padding gives that pixel back, so the
        // content keeps exactly the same room and its text does not rewrap and jump when picked.
        card.BorderThickness = new Avalonia.Thickness(picked ? 2 : 1);
        card.Padding = picked ? new Avalonia.Thickness(10, 8) : new Avalonia.Thickness(11, 9);
        card.BorderBrush = picked ? accent : new ImmutableSolidColorBrush(Color.Parse("#40808080"));
        card.Background = picked
            ? new ImmutableSolidColorBrush(Color.Parse("#22808080"))
            : Brushes.Transparent;
    }

    private static Border Badge(string text, IBrush accent, Icon? icon = null)
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = 10,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brushes.White
        };
        return new Border
        {
            Background = accent,
            CornerRadius = new Avalonia.CornerRadius(3),
            Padding = new Avalonia.Thickness(5, 1),
            Child = icon is not { } symbol ? label : new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 3,
                Children =
                {
                    new FluentIcon
                    {
                        Icon = symbol,
                        FontSize = 12,
                        IconVariant = IconVariant.Filled,
                        Foreground = Brushes.White,
                        VerticalAlignment = VerticalAlignment.Center
                    },
                    label
                }
            }
        };
    }
}
