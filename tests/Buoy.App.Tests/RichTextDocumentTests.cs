using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Buoy.App.Controls;

namespace Buoy.App.Tests;

public class RichTextDocumentTests
{
    [Fact]
    public void Equivalent_documents_have_equal_signatures()
    {
        var (first, second) = RunSta(() =>
            (RichTextDocument.Signature(Paragraphs("hello buoy")),
             RichTextDocument.Signature(Paragraphs("hello buoy"))));

        Assert.NotEqual("", first);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Same_document_has_stable_signature()
    {
        var (first, second) = RunSta(() =>
        {
            var document = Paragraphs("hello buoy");
            return (RichTextDocument.Signature(document), RichTextDocument.Signature(document));
        });

        Assert.Equal(first, second);
    }

    [Fact]
    public void Text_change_changes_signature()
    {
        var first = RunSta(() => RichTextDocument.Signature(Paragraphs("hello buoy")));
        var second = RunSta(() => RichTextDocument.Signature(Paragraphs("hello buoy!")));

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void Formatting_change_changes_signature()
    {
        var plain = RunSta(() => RichTextDocument.Signature(Paragraphs("hello buoy")));
        var bold = RunSta(() =>
        {
            var document = new FlowDocument();
            var run = new Run("hello buoy") { FontWeight = FontWeights.Bold };
            document.Blocks.Add(new Paragraph(run));
            return RichTextDocument.Signature(document);
        });

        Assert.NotEqual(plain, bold);
    }

    [Fact]
    public void Empty_document_has_empty_signature()
    {
        var signature = RunSta(() => RichTextDocument.Signature(new FlowDocument()));

        Assert.Equal("", signature);
    }

    [Fact]
    public void Whitespace_only_document_has_empty_signature()
    {
        var signature = RunSta(() => RichTextDocument.Signature(Paragraphs("   ")));

        Assert.Equal("", signature);
    }

    [Fact]
    public void Document_with_empty_table_counts_as_content()
    {
        var signature = RunSta(() =>
        {
            var document = new FlowDocument();
            var table = new Table();
            var group = new TableRowGroup();
            var row = new TableRow();
            var cell = new TableCell { Blocks = { new Paragraph() } };
            row.Cells.Add(cell);
            group.Rows.Add(row);
            table.RowGroups.Add(group);
            document.Blocks.Add(table);
            return RichTextDocument.Signature(document);
        });

        Assert.NotEqual("", signature);
    }

    [Fact]
    public void Document_with_inline_image_counts_as_content()
    {
        var signature = RunSta(() =>
        {
            var document = new FlowDocument();
            document.Blocks.Add(new Paragraph(new InlineUIContainer(CreateImage())));
            return RichTextDocument.Signature(document);
        });

        Assert.NotEqual("", signature);
    }

    [Fact]
    public void Inline_image_round_trips_through_xaml_package()
    {
        var hasImage = RunSta(() =>
        {
            var document = new FlowDocument();
            document.Blocks.Add(new Paragraph(new InlineUIContainer(CreateImage())));

            using var stream = new MemoryStream();
            new TextRange(document.ContentStart, document.ContentEnd)
                .Save(stream, DataFormats.XamlPackage);
            stream.Position = 0;

            var loaded = new FlowDocument();
            new TextRange(loaded.ContentStart, loaded.ContentEnd)
                .Load(stream, DataFormats.XamlPackage);

            return RichTextDocument.DescendantBlocks(loaded.Blocks)
                .OfType<Paragraph>()
                .Any(paragraph => paragraph.Inlines
                    .OfType<InlineUIContainer>()
                    .Any(container => container.Child is Image));
        });

        Assert.True(hasImage);
    }

    [Fact]
    public void Text_background_round_trips_through_xaml_package()
    {
        var hasHighlight = RunSta(() =>
        {
            var document = new FlowDocument();
            document.Blocks.Add(new Paragraph(new Run("hello buoy")
            {
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF2, 0xB3))
            }));

            using var stream = new MemoryStream();
            new TextRange(document.ContentStart, document.ContentEnd)
                .Save(stream, DataFormats.XamlPackage);
            stream.Position = 0;

            var loaded = new FlowDocument();
            new TextRange(loaded.ContentStart, loaded.ContentEnd)
                .Load(stream, DataFormats.XamlPackage);

            return RichTextDocument.DescendantBlocks(loaded.Blocks)
                .OfType<Paragraph>()
                .SelectMany(paragraph => paragraph.Inlines.OfType<Run>())
                .Any(run => run.Background is SolidColorBrush { Color: var color }
                    && color == Color.FromRgb(0xFF, 0xF2, 0xB3));
        });

        Assert.True(hasHighlight);
    }

    private static Image CreateImage() => new()
    {
        Source = BitmapSource.Create(
            2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8)
    };

    private static FlowDocument Paragraphs(string text)
    {
        var document = new FlowDocument();
        document.Blocks.Add(new Paragraph(new Run(text)));
        return document;
    }

    private static T RunSta<T>(Func<T> action)
    {
        T result = default!;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                result = action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            throw new InvalidOperationException("STA test body failed", error);
        }

        return result;
    }
}