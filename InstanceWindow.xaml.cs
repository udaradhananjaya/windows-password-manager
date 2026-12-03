using System.Windows;
using System.Windows.Interop;

namespace HelloAutofill;

public partial class InstanceWindow : Window
{
    public InstanceWindow(string message, bool allowForce)
    {
        InitializeComponent();
        Message.Text = message;
        ForceButton.Visibility = allowForce ? Visibility.Visible : Visibility.Collapsed;
        SourceInitialized += (_, _) => { int dark = 1; Native.DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int)); };
    }
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
    private void Force_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var process in App.FindOtherInstances())
                using (process)
                {
                    try { process.Kill(); if (!process.WaitForExit(5000)) throw new InvalidOperationException("The other instance did not close."); }
                    catch (InvalidOperationException) when (process.HasExited) { }
                }
            DialogResult = true;
        }
        catch (Exception ex) { Error.Text = "Could not close the other instance: " + ex.Message; }
    }
}
