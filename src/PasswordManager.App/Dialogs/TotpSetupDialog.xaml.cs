using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using PasswordManager.Core;
using QRCoder;

namespace PasswordManager.App.Dialogs;

/// <summary>Turns 2FA on only after a correct code, so a failed scan cannot lock the user out.</summary>
public partial class TotpSetupDialog : Window
{
    readonly VaultSession _session;
    readonly string _secret = Totp.NewSecret();

    public TotpSetupDialog(VaultSession session)
    {
        InitializeComponent();
        _session = session;
        SecretBox.Text = _secret;

        var uri = Totp.Uri(_secret, Path.GetFileNameWithoutExtension(session.FilePath));
        using var generator = new QRCodeGenerator();
        using var qr = generator.CreateQrCode(uri, QRCodeGenerator.ECCLevel.M);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(new PngByteQRCode(qr).GetGraphic(8));
        image.EndInit();
        QrImage.Source = image;
        Loaded += (_, _) => CodeBox.Focus();
    }

    void OnTurnOn(object sender, RoutedEventArgs e)
    {
        if (!Totp.Verify(_secret, CodeBox.Text, DateTimeOffset.UtcNow))
        {
            ErrorText.Text = "That code is not correct. Check that the clock on this PC and your phone are right.";
            return;
        }
        if (Ui.Commit(_session, d => d.TotpSecret = _secret)) DialogResult = true;
    }
}
