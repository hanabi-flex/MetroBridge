# User guide

[한국어](usage.md) | **English** | [日本語](usage.ja.md)

How to install MetroBridge and connect it to Hmmsim Metro or JR EAST Train Simulator (JRETS). See the [README](../../README.en.md) for an introduction and downloads.

The pictures are examples taken with a simulated controller. Device and port names differ on each PC.

## Contents

- [What you need](#what-you-need)
- [Installation](#installation)
- [Pages](#pages)
- [Checking the controller](#checking-the-controller)
- [Connecting to Hmmsim Metro](#connecting-to-hmmsim-metro)
- [Connecting to JRETS](#connecting-to-jrets)
- [Settings](#settings)
- [Updates](#updates)
- [Troubleshooting](#troubleshooting)
- [Uninstalling](#uninstalling)

## What you need

| For | Requirement |
| --- | --- |
| PC | Windows 10 version 2004 or later, or Windows 11, with an Intel or AMD processor (x64). ARM PCs are not supported. |
| Controller | TAITO SLPH-00051 and the ELECOM JC-PS101USV USB adapter |
| Hmmsim Metro | A pair of linked virtual COM ports. You can create one with [SerialLoom](https://www.serialloom.com/download/). |
| JRETS 211 series (experimental) | The USB/IP driver, Steam Input and administrator rights. Installing SerialLoom also installs the driver. |

MetroBridge includes .NET and the Windows App SDK, so you do not need to install them.

## Installation

Download one of the two editions from [GitHub Releases](https://github.com/hanabi-flex/MetroBridge/releases/latest). They have the same features and share their settings.

| Edition | File | Notes |
| --- | --- | --- |
| Portable | `MetroBridge-vVERSION-win-x64.zip` | Just unzip it. Recommended if you use HidHide. |
| Installer | `MetroBridge-vVERSION-win-x64.msix` | Adds a Start menu entry and can be removed from Windows Settings. |

### Portable

1. Unzip the file into a new folder. Do not overwrite the folder of an earlier version.
2. Run `MetroBridge.exe`. It needs the `bin` and `lang` folders, so do not move the executable on its own.

### Installer

Windows installs an MSIX only if it is signed with a certificate that the PC trusts. If the release includes a certificate file (`.cer`), you have to import it first. If you do not want to import a certificate, use the portable edition.

1. Check that the thumbprint of the certificate file matches the one in the release notes.
2. Open the certificate file and choose **Install Certificate** → **Local Machine** → **Place all certificates in the following store** → **Trusted People**. This requires administrator rights. Do not put it in **Trusted Root Certification Authorities**.
3. Double-click the `.msix` file and select **Install**.

You only need to import the certificate once.

## Pages

| Page | What you can do |
| --- | --- |
| Drive | Choose the game and connect, see the current notches and buttons, synchronize P0, set the DSD and reverser |
| Hmmsim train profiles | Change the notch output and button functions for each train |
| JRETS buttons | Assign the button functions used in JRETS |
| Controller setup | Register positions yourself, or restore the measured patterns, if positions are shown incorrectly |
| Diagnostics | See the raw input, test messages, read the event log |
| Settings | Connection options, theme, language, update check, exporting and importing settings |

Most settings cannot be changed while connected. Disconnect first.

## Checking the controller

1. Connect the SLPH-00051 to the USB adapter. Close other programs that use the controller, such as Denconv.
2. Start MetroBridge. If there is only one supported adapter, it is selected automatically.
3. Move the handles, press the buttons and check that the **Drive** page follows. You do not have to be connected to a game.

### Why P0 has to be synchronized

This controller sends the same signal for power P0 and P4. MetroBridge tells them apart by the order in which the handle moves, so you have to show it where the actual P0 is when you start and whenever you plug the controller back in.

- Hmmsim Metro: put the power handle in its actual P0 position and select **Sync P0**.
- JRETS: hold SELECT and START together for 1 second in the game.

P0 and P4 can be confused if you move the handle very quickly. If the output is not 0 at the actual P0, synchronize again.

### If positions are shown incorrectly

![Controller setup page](../images/en/calibration.png)

The measured patterns are applied automatically to the supported adapter, so you normally do not need to register anything. If positions are still shown incorrectly, register them on the **Controller setup** page.

1. Put the handles at P0 and B0, release all buttons and select **Register reference point**.
2. Keep the brake at B0 and register P0–P5 in order. **Register current position** moves on to the next item.
3. Keep the power handle at P0 and register B0–B8 and EB.
4. Return both handles to P0 and B0, then register A, B, C, SELECT and START while holding each one.
5. When all 21 items are done, select **Save registration**.

Your own registration is used only for Hmmsim Metro. JRETS always uses the measured patterns.

## Connecting to Hmmsim Metro

![Drive page connected to Hmmsim Metro](../images/en/drive.png)

### 1. Create virtual COM ports

1. Install and start [SerialLoom](https://www.serialloom.com/download/).
2. Under **Virtual ports**, choose **New pair** to create two linked ports. The steps below use COM10 and COM11 as an example.
3. Keep SerialLoom running while you play.

### 2. Set up the game

Select COM11 in the Arduino settings of Hmmsim Metro. Do not select the same port in both programs.

### 3. Connect

1. Choose **Hmmsim Metro** on the **Drive** page.
2. Select COM10 as the serial port and a profile that suits the train you are going to drive.
3. Put the power handle in its actual P0 position and select **Sync P0**.
4. Keep the handle at P0 and select **Connect**.

MetroBridge sends the current handle positions as soon as it connects. Before you connect, check that the positions on screen match the real ones.

The first time, check the notches and buttons while the train is stopped.

> [!NOTE]
> Even if you press no button, the default profiles send headlights off, AC/DC changeover AC and regenerative brake cutout normal from the moment you connect. If you tried the buttons before connecting, the changed values are sent instead; press the button once more or restart MetroBridge to reset them. If you connect in a DC section, first set SELECT to **Not assigned** in **Hmmsim train profiles**.

### Train profiles

![Train profiles page](../images/en/profiles.png)

**Two handles, fractional** is selected at first. It was tested with train 311025. For trains that do not handle fractional notches well, choose **Two handles, whole numbers**. You can change the value sent for each notch (power 0–4, brake 0–9) and select **Save**.

You can choose a function and an action for each button.

| Action | Description |
| --- | --- |
| While held | Sends the active value only while you hold the button. |
| Toggle | Switches between the active and inactive values on every press. It is inactive when the program starts, and presses before connecting count as well. |
| Once | Sends the active value once per press. |

The default functions are A = headlights, B = horn, C = headlight dimmer, SELECT = AC/DC changeover and START = regenerative brake cutout. Some trains do not have all of them.

## Connecting to JRETS

![Drive page connected to JRETS](../images/en/jrets.png)

This experimental feature drives the 211 series through a virtual Xbox 360 controller. Other trains have not been tested.

### 1. Hide the real controller

If Steam also detects the real controller, the inputs can overlap. In that case, hide the real controller with [HidHide](https://github.com/nefarius/HidHide/releases/latest).

1. Install HidHide and restart the PC.
2. Plug in the USB adapter and turn on **Set up HidHide automatically** on the **Settings** page of MetroBridge.
3. Read what will be changed and select **Set up**.
4. If Steam was running, unplug the USB adapter and plug it back in.

MetroBridge adds itself to the allowed applications and the USB adapter to the hidden devices, then turns on device hiding. It does not remove other entries. If device hiding was off, other devices in the list will be hidden too.

It checks this every time it starts and whenever you plug in the adapter, so you do not have to change anything after installing a new version or plugging the adapter into another USB port. When you turn the option off, you can choose whether to remove the entries MetroBridge added. Device hiding stays on either way.

#### Set it up yourself

If you do not use the automatic setup, set up HidHide yourself.

1. In HidHide Configuration Client, add `MetroBridge.exe` under **Applications**. Without this, MetroBridge cannot find the controller either.
2. Under **Devices**, select the USB adapter and turn on **Enable device hiding**.
3. Unplug the USB adapter, plug it back in and restart MetroBridge.

HidHide identifies programs by their file path. Add MetroBridge again if you move the portable folder or unzip a new version into another folder. The path of the installer edition changes with every update.

### 2. Create the virtual controller

1. Choose **JRETS 211 series (experimental)** on the **Drive** page and select **Connect as administrator**.
2. Allow administrator rights. MetroBridge restarts and creates the virtual controller.
3. Start Steam and JRETS after that.
4. In Steam, open the controller settings for JRETS, enable Steam Input and apply the official **Xbox360 Basic** layout.

### 3. Match the notches and synchronize

1. While driving in the game, put the power handle at the actual P0 and the brake handle exactly at one of B0–B8 or EB. Set the power in the game to N and its brake according to the table below. For example, when the handles are at P0/B8, the game must be at N/B7.
2. Hold SELECT and START together for 1 second, then release them. MetroBridge starts sending notches and buttons.
3. Do the same again to stop sending.

| Actual handle | Game |
| --- | --- |
| P0–P5 | N–P5 |
| B0 | N (released) |
| B1 | HB |
| B2–B8 | B1–B7 |
| EB | EB |

Synchronization ends when you leave the game window or the controller is unplugged. Also match the notches and synchronize again whenever the game HUD no longer matches the handles, for example after the game applies the brake by itself right after a stop.

### JRETS buttons

![JRETS buttons page](../images/en/jrets-buttons.png)

Choose the function of the five buttons on the **JRETS buttons** page. Changes are saved immediately. The defaults are A = EB reset, B = cruise / exhaust brake (downhill 2), C = air horn, SELECT = ATS confirmation and START = alarm continuation. Horns sound while held; the other functions are sent once per press.

Details and the range of tests are in the [JRETS 211 series document](../JRETS-211.md) (Korean).

## Settings

![Settings page](../images/en/settings.png)

| Setting | Description |
| --- | --- |
| Connect at startup | Connects to the last selected game. JRETS connects automatically only when MetroBridge runs as administrator. |
| Reconnect after an error | Reconnects when the input or port for Hmmsim Metro is lost. |
| Send interval, Settling time | You normally do not need to change these. |
| Set up HidHide automatically | Hides the USB adapter from other programs, such as Steam. See [Hide the real controller](#1-hide-the-real-controller). |
| Send notches when disconnecting | Sets the last notches to send when you disconnect. |
| Theme, Language | MetroBridge is available in Korean, English and Japanese. You can add other languages with a [translation file](translate.en.md). |
| Check for updates at startup | Checks GitHub for a new stable release. |
| Settings file | Exports or imports the train profiles and connection settings as a JSON file. |

Settings and logs are stored in `%LocalAppData%\MetroBridge`. The portable and installer editions store the theme separately.

## Updates

MetroBridge tells you at startup when a new stable release is available. **Open download page** opens the release page in your browser. MetroBridge never downloads or installs anything by itself.

1. Close MetroBridge.
2. Portable: unzip the new ZIP into a new folder. Installer: open the new `.msix` file and select **Update**.
3. If you set up HidHide yourself, add the new `MetroBridge.exe` to its application list.

Your settings are kept. The notice does not appear while you are connected to a game; it is shown after you disconnect. To stop the notice, select **Skip this version** or turn off the update check in Settings.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| The controller is not found | Plug the USB adapter in again. If you use HidHide, turn on **Set up HidHide automatically** or check that the `MetroBridge.exe` you are running is on its application list. |
| The automatic HidHide setup does not work | Read the message under **Set up HidHide automatically** on the **Settings** page. If HidHide Configuration Client is open, close it and restart MetroBridge. |
| The installed edition does not start | If Windows reported an error during installation, its app registration may be damaged. Use the portable edition. It uses the same settings. |
| The serial port is not listed | Check that SerialLoom is running, then select the refresh button. |
| The port is missing in the game | The game appears to offer only COM2 to COM11. Change the port number to one of these in SerialLoom. |
| The port cannot be opened | Check that the game and MetroBridge do not use the same port and that no other program is using it. |
| Connected, but no notches arrive | Check that you synchronized at the actual P0 position. |
| Power is shown at the actual P0 | Synchronize again at the actual P0 position. |
| The emergency brake is applied suddenly | MetroBridge sends the emergency brake if the controller plug loses contact even briefly. Plug it back in and synchronize at the actual P0 position. |
| The virtual controller cannot be created | Check that the USB/IP driver is installed. |
| Inputs overlap in JRETS | Check that Steam shows only the virtual Xbox controller. If not, [hide the real controller](#1-hide-the-real-controller). |

![Diagnostics page](../images/en/diagnostics.png)

If this does not help, open a [GitHub issue](https://github.com/hanabi-flex/MetroBridge/issues). **Open log folder** on the **Diagnostics** page shows where `events.log` is. Check it for personal information, such as your account name, before you attach it.

See also the [known limitations](../LIMITATIONS.md) (Korean).

## Uninstalling

- Portable: delete the folder.
- Installer: remove MetroBridge in Windows **Settings** → **Apps**.

To remove the settings as well, delete the `%LocalAppData%\MetroBridge` folder. SerialLoom and HidHide have to be removed separately.
