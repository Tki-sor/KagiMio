using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Controls;

/// <summary>
/// Renders a password or passphrase with subtle semantic character coloring
/// (letters in primary foreground, digits in ice blue, symbols in soft purple)
/// while remaining selectable and automatically theme-reactive.
/// </summary>
public sealed class TokenizedPasswordText : SelectableTextBlock
{
    public static readonly StyledProperty<IReadOnlyList<PasswordToken>?> TokensProperty =
        AvaloniaProperty.Register<TokenizedPasswordText, IReadOnlyList<PasswordToken>?>(nameof(Tokens));

    private INotifyCollectionChanged? _subscribedCollection;

    static TokenizedPasswordText()
    {
        TokensProperty.Changed.AddClassHandler<TokenizedPasswordText>((control, e) =>
        {
            control.OnTokensChanged(e.OldValue as IReadOnlyList<PasswordToken>, e.NewValue as IReadOnlyList<PasswordToken>);
        });
    }

    public TokenizedPasswordText()
    {
        ActualThemeVariantChanged += (_, _) => RebuildInlines();
    }

    public IReadOnlyList<PasswordToken>? Tokens
    {
        get => GetValue(TokensProperty);
        set => SetValue(TokensProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        RebuildInlines();
    }

    private void OnTokensChanged(IReadOnlyList<PasswordToken>? oldValue, IReadOnlyList<PasswordToken>? newValue)
    {
        if (_subscribedCollection is not null)
        {
            _subscribedCollection.CollectionChanged -= OnCollectionChanged;
            _subscribedCollection = null;
        }

        if (newValue is INotifyCollectionChanged observable)
        {
            _subscribedCollection = observable;
            _subscribedCollection.CollectionChanged += OnCollectionChanged;
        }

        RebuildInlines();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        RebuildInlines();
    }

    private void RebuildInlines()
    {
        Inlines ??= new InlineCollection();
        Inlines.Clear();

        var tokens = Tokens;
        if (tokens is null || tokens.Count == 0)
        {
            return;
        }

        var letterBrush = ResolveBrush("TokenLetterBrush", Foreground ?? Brushes.White);
        var digitBrush = ResolveBrush("TokenDigitBrush", Brushes.DodgerBlue);
        var symbolBrush = ResolveBrush("TokenSymbolBrush", Brushes.MediumPurple);

        foreach (var token in tokens)
        {
            var run = new Run(token.Text)
            {
                Foreground = token.Kind switch
                {
                    PasswordTokenKind.Digit => digitBrush,
                    PasswordTokenKind.Symbol => symbolBrush,
                    _ => letterBrush
                }
            };
            Inlines.Add(run);
        }
    }

    private IBrush ResolveBrush(string resourceKey, IBrush fallback)
    {
        if (this.TryFindResource(resourceKey, ActualThemeVariant, out var found) && found is IBrush brush)
        {
            return brush;
        }

        if (Application.Current is not null
            && Application.Current.TryGetResource(resourceKey, ActualThemeVariant, out var appFound)
            && appFound is IBrush appBrush)
        {
            return appBrush;
        }

        return fallback;
    }
}
