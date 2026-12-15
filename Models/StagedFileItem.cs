using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;
using DropHold.Native;

namespace DropHold.Models;

public sealed class StagedFileItem : INotifyPropertyChanged
{
    private bool _isSelected = true;

    public string FullPath { get; }
    public string Name { get; }
    public string DirectoryName { get; }
    public bool IsDirectory { get; }
    public string DetailsText { get; }
    public ImageSource? Icon { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public StagedFileItem(string fullPath)
    {
        FullPath = fullPath;
        IsDirectory = Directory.Exists(fullPath);

        var name = Path.GetFileName(fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        Name = string.IsNullOrWhiteSpace(name) ? fullPath : name;
        DirectoryName = Path.GetDirectoryName(fullPath) ?? string.Empty;
        DetailsText = BuildDetailsText(fullPath, IsDirectory);
        Icon = Win32Interop.GetFileOrFolderIcon(fullPath);
    }

    private static string BuildDetailsText(string path, bool isDirectory)
    {
        if (isDirectory)
        {
            return "Folder";
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return "File";
            return FormatBytes(info.Length);
        }
        catch
        {
            return "File";
        }
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return unitIndex == 0 ? $"{bytes} B" : $"{value:0.#} {units[unitIndex]}";
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
