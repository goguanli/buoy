using Buoy.App.Services;

namespace Buoy.App.Tests;

public class UserErrorTextTests
{
    [Fact]
    public void Frozen_animation_maps_to_friendly_drag_message()
    {
        var error = new InvalidOperationException(
            "无法在“System.Windows.Media.ScaleTransform”上激活“ScaleX”属性，因为该对象已密封或已冻结。");

        var text = UserErrorText.For(error);

        Assert.Contains("拖动", text);
        Assert.DoesNotContain("ScaleTransform", text);
        Assert.DoesNotContain("冻结", text);
    }

    [Fact]
    public void Permission_error_gets_specific_hint()
    {
        Assert.Contains("权限", UserErrorText.For(new UnauthorizedAccessException("denied")));
    }

    [Fact]
    public void Unknown_error_hides_raw_message()
    {
        var text = UserErrorText.For(new Exception("0x80070005 raw details"));

        Assert.DoesNotContain("0x80070005", text);
        Assert.Contains("数据", text);
    }
}
