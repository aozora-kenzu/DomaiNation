using Avalonia.Controls;

namespace DomaiNation.App.Views;

public partial class ModalOverlaysView : UserControl
{
    public ModalOverlaysView()
    {
        InitializeComponent();
    }

    public void FocusCommandPaletteSearch()
    {
        PaletteSearchBox?.Focus();
    }
}
