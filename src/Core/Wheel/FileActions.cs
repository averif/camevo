namespace WheelConvt.Core.Wheel;

public enum FileAction { Share, Float, Copy, Move, CopyPath, Terminal }

public static class FileActions
{
    public static string Label(this FileAction action) => UserMessages.Text($"Action_{action}");

    public static WheelModel Model(int count)
    {
        if (count == 0)
        {
            return new WheelModel([], WheelMessage.NoFilesInDrag, []);
        }
        var indexes = Enumerable.Range(0, count).ToArray();
        return new WheelModel([.. Enum.GetValues<FileAction>().Select(action => new WheelItem(null, indexes, [], Action: action))], WheelMessage.None, []);
    }
}
