# MetroBridge

[한국어](README.md) | **English** | [日本語](README.ja.md)

MetroBridge is a Windows program that lets you drive Hmmsim Metro and JR EAST Train Simulator (JRETS) with the TAITO SLPH-00051, a train controller for the PlayStation. It reads the power and brake handles and the buttons, and turns them into signals the game accepts.

![Drive page](docs/images/en/drive.png)

The picture is an example taken with a simulated controller.

## Features

- **Two games**: choose Hmmsim Metro or the JRETS 211 series (experimental) in one program.
- **Your handles, notch for notch**: power P0–P5 and brake B0–B8 and EB are matched to the notches of the game, and the values being sent are always on screen.
- **Train profiles**: change the notch values and the functions of the five buttons for each train. Fractional notches are supported.
- **Emergency brake on unplugging**: if the controller is unplugged while you drive, MetroBridge sends the emergency brake and no power until you synchronize again.
- **Korean, English and Japanese**: other languages can be added with a [translation file](docs/guide/translate.en.md).
- **Update notice**: tells you at startup when a new stable release is available.

## Requirements

| For | Requirement |
| --- | --- |
| PC | Windows 10 version 2004 or later, or Windows 11, x64 |
| Controller | TAITO SLPH-00051 + ELECOM JC-PS101USV USB adapter |
| Hmmsim Metro | A pair of virtual COM ports, for example from [SerialLoom](https://www.serialloom.com/download/) |
| JRETS 211 series (experimental) | USB/IP driver (included in SerialLoom), Steam Input, administrator rights |

Both games have been tested with the real controller, but only with a few trains. Other trains and long or high-speed runs have not been tested. See the [test results](docs/TESTS.md) (Korean).

## Download and guides

Download MetroBridge from [GitHub Releases](https://github.com/hanabi-flex/MetroBridge/releases/latest).

| Edition | Description |
| --- | --- |
| Portable (`.zip`) | Unzip it and run `MetroBridge.exe`. |
| Installer (`.msix`) | Adds a Start menu entry. Available from v0.4.0. |

- [User guide](docs/guide/usage.en.md): installation, connecting to the games, troubleshooting
- [Creating a translation file](docs/guide/translate.en.md)
- [Changelog](CHANGELOG.md) (Korean)
- [Known limitations](docs/LIMITATIONS.md) (Korean)

Please report bugs and suggest features in the [GitHub issues](https://github.com/hanabi-flex/MetroBridge/issues). English and Japanese are welcome.

## Building

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run this in Windows PowerShell. Visual Studio is not needed. The first build downloads NuGet packages and HIDMaestro, so it needs an internet connection.

```powershell
.\build.ps1
```

After the automated tests and the interface test, `dist` contains:

- `MetroBridge`: the program folder, ready to run
- `MetroBridge-vVERSION-win-x64.zip`: the portable edition
- `MetroBridge-vVERSION-win-x64.msix`: the installer. To sign it, pass `-CertificateThumbprint` and `-TimestampUrl`. With a self-signed certificate, the build also writes `MetroBridge.cer` for users to import. Windows does not install an unsigned file.
- `tools`: the automated tests and diagnostic commands

The developer documents in [docs](docs) are in Korean.

## License

[MIT](LICENSE). The licenses of the included components are in the `licenses` folder of the program.

MetroBridge is an unofficial personal project and is not affiliated with the game developers, TAITO or ELECOM.
