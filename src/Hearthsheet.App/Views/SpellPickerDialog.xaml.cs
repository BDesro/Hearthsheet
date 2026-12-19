using System.Windows;

namespace Hearthsheet.App.Views;

public partial class SpellPickerDialog
{
    public SpellPickerDialog() => InitializeComponent();

    /// <summary>Closes with "custom": the caller opens the typed-in quick add.</summary>
    private void OnCustom(object sender, RoutedEventArgs e) => DialogResult = true;
}
