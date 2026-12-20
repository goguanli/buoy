using System;

namespace Buoy.App.Services;

/// <summary>把技术异常翻译成用户能看懂的一句话，技术细节留给对话框里的“详情”。</summary>
public static class UserErrorText
{
    public static string For(Exception error)
    {
        if (error is InvalidOperationException
            && (error.Message.Contains("冻结") || error.Message.Contains("frozen", StringComparison.OrdinalIgnoreCase)))
        {
            return "刚才的拖动没有完成，界面动画出了点小状况，卡片已经回到原位。可以再试一次。";
        }

        if (error is UnauthorizedAccessException)
        {
            return "没有权限访问本地数据文件，请检查系统权限后再试一次。";
        }

        if (error is System.IO.IOException)
        {
            return "读写本地数据时遇到问题，请确认磁盘空间充足后再试一次。";
        }

        if (error.GetType().Name == "SqliteException")
        {
            return "保存数据时遇到问题，现有数据没有被破坏，可以稍后重试。";
        }

        return "刚才的操作没有完成，你的数据没有受影响，可以再试一次。";
    }
}
