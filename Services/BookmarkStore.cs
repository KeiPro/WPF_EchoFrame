using System.IO;
using System.Text.Json;
using EchoFrame.Models;

namespace EchoFrame.Services;

internal sealed class BookmarkStore(string path)
{
    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EchoFrame", "bookmarks.json");

    public List<FrameBookmark> Load()
    {
        try
        {
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<List<FrameBookmark>>(json) ?? [];
        }
        catch (FileNotFoundException)
        {
            return [];
        }
        catch (DirectoryNotFoundException)
        {
            return [];
        }
    }

    public List<FrameBookmark> Add(FrameBookmark bookmark) =>
        Change(bookmarks => bookmarks.Insert(0, bookmark));

    public List<FrameBookmark> Remove(Guid id) =>
        Change(bookmarks => bookmarks.RemoveAll(bookmark => bookmark.Id == id));

    private List<FrameBookmark> Change(Action<List<FrameBookmark>> change)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Serialize writes across app instances and apply each change to the latest file.
        using var gate = File.Open(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
        var bookmarks = Load();
        change(bookmarks);

        // The previous file stays readable if writing the new JSON fails.
        string temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(bookmarks));
        File.Move(temporary, path, overwrite: true);
        return bookmarks;
    }
}
