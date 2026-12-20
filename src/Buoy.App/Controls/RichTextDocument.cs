using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Documents;

namespace Buoy.App.Controls;

public static class RichTextDocument
{
    /// <summary>任务详情富文本在数据库里的前缀（XamlPackage 的 Base64）。</summary>
    public const string XamlPrefix = "buoy:xaml:";

    public static bool IsEmpty(FlowDocument document) =>
        !DescendantBlocks(document.Blocks).OfType<Table>().Any() &&
        !DescendantBlocks(document.Blocks).OfType<BlockUIContainer>().Any(block => block.Child is not null) &&
        !DescendantBlocks(document.Blocks)
            .OfType<Paragraph>()
            .Any(HasContent);

    // 内嵌图片等 UI 元素本身也算内容，否则只放了图片的描述会被当成空白清掉
    private static bool HasContent(Paragraph paragraph) =>
        new TextRange(paragraph.ContentStart, paragraph.ContentEnd).Text.Trim().Length > 0 ||
        paragraph.Inlines.Any(IsEmbeddedElement);

    private static bool IsEmbeddedElement(Inline inline) =>
        inline is InlineUIContainer { Child: not null } ||
        inline is Span span && span.Inlines.Any(IsEmbeddedElement);

    // XamlPackage 包内含时间戳，字节每次保存都不同，不能用于脏检查
    public static string Signature(FlowDocument document)
    {
        if (IsEmpty(document))
        {
            return "";
        }

        var range = new TextRange(document.ContentStart, document.ContentEnd);
        using var stream = new MemoryStream();
        range.Save(stream, DataFormats.Xaml);
        return Convert.ToBase64String(stream.ToArray());
    }

    public static IEnumerable<Block> DescendantBlocks(BlockCollection blocks)
    {
        foreach (var block in blocks)
        {
            yield return block;

            var children = block switch
            {
                Section section => DescendantBlocks(section.Blocks),
                List list => list.ListItems.SelectMany(item => DescendantBlocks(item.Blocks)),
                Table table => table.RowGroups
                    .SelectMany(group => group.Rows)
                    .SelectMany(row => row.Cells)
                    .SelectMany(cell => DescendantBlocks(cell.Blocks)),
                _ => Enumerable.Empty<Block>()
            };

            foreach (var child in children)
            {
                yield return child;
            }
        }
    }
}