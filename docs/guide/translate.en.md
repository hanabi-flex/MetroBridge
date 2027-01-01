# Creating a translation file

[한국어](translate.md) | **English** | [日本語](translate.ja.md)

MetroBridge includes Korean, English and Japanese. You can show it in another language by adding a JSON translation file; you do not have to rebuild the program.

## Steps

French (`fr-FR`) is used as an example.

1. Download [en-US.json](../../src/lang/en-US.json) and rename it to `fr-FR.json`. With the portable edition you can also copy the file from the `lang` folder of the program.
2. Open it in Notepad or a code editor and change the values at the top. Save the file as UTF-8.

   ```json
   {
     "formatVersion": 1,
     "locale": "fr-FR",
     "displayName": "Français",
     "strings": {
   ```

   | Item | Value |
   | --- | --- |
   | `formatVersion` | Leave it as `1`. |
   | `locale` | The language code. It must match the file name without `.json`. |
   | `displayName` | The name shown in the language list. It cannot be empty. |
   | `strings` | The texts to translate |

3. In `strings`, translate the text to the right of each colon. Leave the name on the left as it is.
4. Put the file in one of these folders. Create the folder if it does not exist.
   - Portable: the `lang` folder next to `MetroBridge.exe`
   - Installer: the `%LocalAppData%\MetroBridge\lang` folder. It also works with the portable edition, and files there are kept when you change to a new version.
5. Restart MetroBridge and choose the new language under **Settings** → **Language**.

## Rules

| Item | Rule |
| --- | --- |
| Names in braces such as `{port}` | They are replaced by actual values. Do not translate or remove them. You may move them within the sentence. |
| `"` and `\` | Write them as `\"` and `\\` inside a text. |
| Comma at the end of a line | Required on every line except the last text. |
| Comments | `//` and `/* */` are not allowed. |
| Names such as P0, B8, EB, PowerNotch, COM10 | Do not translate them. |

Texts that are missing or empty, or whose names in braces differ from the English ones, are shown in English. A partial translation therefore works too.

If both folders contain a file for the same language, the one in `%LocalAppData%\MetroBridge\lang` is used.

## If the language is not listed

- Check that the file name and `locale` are the same.
- Check that `formatVersion` is `1` without quotation marks.
- Check the JSON syntax. The following command reports an error if something is wrong. Run it in **Windows PowerShell**; PowerShell 7 does not report trailing commas or comments. Change the path to where your file is.

  ```powershell
  Get-Content "$env:LocalAppData\MetroBridge\lang\fr-FR.json" -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null
  ```

If you would like to share your translation, please open a [GitHub issue](https://github.com/hanabi-flex/MetroBridge/issues).
