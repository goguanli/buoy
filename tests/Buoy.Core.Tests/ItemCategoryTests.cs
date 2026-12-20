using System;
using System.Linq;
using Buoy.Core;
using Xunit;

namespace Buoy.Core.Tests;

public sealed class ItemCategoryTests
{
    [Fact]
    public void Suggestions_AreUsableAndDistinct()
    {
        Assert.True(ItemCategory.Suggestions.Length >= 8);
        Assert.Contains("工具", ItemCategory.Suggestions);
        Assert.Contains("办公用品", ItemCategory.Suggestions);
        Assert.Equal(
            ItemCategory.Suggestions.Length,
            ItemCategory.Suggestions.Distinct(StringComparer.Ordinal).Count());
        Assert.All(ItemCategory.Suggestions, value => Assert.False(string.IsNullOrWhiteSpace(value)));
    }
}
