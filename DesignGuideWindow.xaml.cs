using System.IO;
using System.Windows;
using System.Windows.Input;

namespace DropHold;

public partial class DesignGuideWindow : Window
{
    private readonly MainWindow _shelf;
    private readonly string _demoRoot = Path.Combine(Path.GetTempPath(), $"DropHold-DesignGuide-{Guid.NewGuid():N}");
    private readonly string _demoFileName = "design-guide-note.txt";
    private string _demoFilePath = string.Empty;
    private System.Windows.Point _dragStart;
    private bool _dragArmed;
    private int _copyNumber;

    public DesignGuideWindow(MainWindow shelf)
    {
        InitializeComponent();
        _shelf = shelf;
        _demoFilePath = Path.Combine(_demoRoot, "source", _demoFileName);
        ResetDemoFile();
    }

    private void ShowShelf_Click(object sender, RoutedEventArgs e)
    {
        _shelf.ToggleOrExpandFromUser();
        DemoStatusText.Text = "The live shelf was toggled. You can also press Ctrl+Alt+D while this guide is open.";
    }

    private void ResetDemo_Click(object sender, RoutedEventArgs e)
    {
        ResetDemoFile();
        DemoStatusText.Text = "A fresh sample file is ready. Drag it to the real shelf.";
    }

    private void ResetDemoFile()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_demoFilePath)!);
        Directory.CreateDirectory(Path.Combine(_demoRoot, "output"));
        File.WriteAllText(_demoFilePath,
            "Drop&Hold design guide sample. This disposable file lives only in this guide's temporary folder.");
        DemoFilePathText.Text = _demoFilePath;
    }

    private void DemoFile_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !File.Exists(_demoFilePath)) return;
        _dragStart = e.GetPosition(DemoFileCard);
        _dragArmed = true;
    }

    private void DemoFile_MouseMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragArmed || e.LeftButton != MouseButtonState.Pressed) return;

        System.Windows.Point current = e.GetPosition(DemoFileCard);
        if (Math.Abs(current.X - _dragStart.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - _dragStart.Y) < SystemParameters.MinimumVerticalDragDistance)
            return;

        _dragArmed = false;
        var data = new System.Windows.DataObject(System.Windows.DataFormats.FileDrop, new[] { _demoFilePath });
        System.Windows.DragDrop.DoDragDrop(DemoFileCard, data, System.Windows.DragDropEffects.Copy);
        DemoStatusText.Text = "Sample drag ended. If you staged it, drag it from the shelf into the drop zone.";
    }

    private void DemoTarget_DragEnter(object sender, System.Windows.DragEventArgs e) => SetDropEffect(e);

    private void DemoTarget_DragOver(object sender, System.Windows.DragEventArgs e) => SetDropEffect(e);

    private static void SetDropEffect(System.Windows.DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(System.Windows.DataFormats.FileDrop)
            ? System.Windows.DragDropEffects.Copy
            : System.Windows.DragDropEffects.None;
        e.Handled = true;
    }

    private void DemoTarget_Drop(object sender, System.Windows.DragEventArgs e)
    {
        if (e.Data.GetData(System.Windows.DataFormats.FileDrop) is string[] paths)
        {
            foreach (string source in paths)
            {
                if (!File.Exists(source)) continue;
                string destination = Path.Combine(Path.Combine(_demoRoot, "output"),
                    $"copy-{++_copyNumber}-{Path.GetFileName(source)}");
                File.Copy(source, destination, overwrite: false);
            }
        }

        SetDropEffect(e);
        DemoStatusText.Text = "The guide received a temporary copy. In the popup, choose Copy to keep the sample or Cut to send the sample to the Recycle Bin. Reset creates a fresh sample.";
    }
}
