using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace TraQ.Windows.Views;

[GeneratedBindableCustomProperty]
public sealed partial record MessageBodyPart(string Text, StampImage? Stamp = null, double Size = 0);

public sealed partial class MessageBodyView : UserControl
{
    private readonly RichTextBlock _textBlock = new()
    {
        IsTextSelectionEnabled = true,
        TextWrapping = TextWrapping.Wrap
    };

    private readonly List<Image> _boundImages = [];
    private IReadOnlyList<MessageBodyPart>? _parts;

    public MessageBodyView() => Content = _textBlock;

    public IReadOnlyList<MessageBodyPart>? Parts
    {
        get => _parts;
        set
        {
            if (ReferenceEquals(_parts, value))
            {
                return;
            }
            _parts = value;
            Render(value);
        }
    }

    private void Render(IReadOnlyList<MessageBodyPart>? parts)
    {
        foreach (var image in _boundImages)
        {
            StampImage.Unbind(image);
        }
        _boundImages.Clear();
        _textBlock.Blocks.Clear();

        if (parts is null || parts.Count == 0)
        {
            return;
        }

        var paragraph = new Paragraph();
        _textBlock.Blocks.Add(paragraph);

        foreach (var part in parts)
        {
            if (part.Stamp is { } stamp)
            {
                var image = new Image
                {
                    Width = part.Size,
                    Height = part.Size,
                    Stretch = Stretch.Uniform,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(1, 0, 1, -4)
                };
                ToolTipService.SetToolTip(image, part.Text);
                AutomationProperties.SetName(image, part.Text);
                stamp.Bind(image);
                _boundImages.Add(image);
                paragraph.Inlines.Add(new InlineUIContainer { Child = image });
                continue;
            }

            var normalized = part.Text.Replace("\r\n", "\n").Replace('\r', '\n');
            var lines = normalized.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    paragraph = new Paragraph();
                    _textBlock.Blocks.Add(paragraph);
                }
                if (lines[i].Length > 0)
                {
                    paragraph.Inlines.Add(new Run { Text = lines[i] });
                }
            }
        }
    }
}
