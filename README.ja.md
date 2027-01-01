# MetroBridge

[한국어](README.md) | [English](README.en.md) | **日本語**

PlayStation用の電車コントローラーTAITO SLPH-00051で、Hmmsim MetroとJR EAST Train Simulator(JRETS)を運転できるようにするWindowsプログラムです。コントローラーの力行・ブレーキハンドルとボタンを読み取り、ゲームが受け取れる信号に変換します。

![運転画面](docs/images/ja/drive.png)

画像は仮想のコントローラーで撮影した例です。

## 主な機能

- **2つのゲームに対応**: 1つのプログラムで、Hmmsim MetroとJRETS 211系(実験的機能)を選んで接続できます。
- **ハンドルの位置をそのまま反映**: 力行P0〜P5とブレーキB0〜B8、EBをゲームのノッチに対応させ、送信中の値を画面に表示します。
- **車両ごとのプロファイル**: 車両ごとにノッチの値と5つのボタンの機能を変更できます。小数のノッチも送信できます。
- **取り外し時の非常ブレーキ**: 運転中にコントローラーが抜けると非常ブレーキを送信し、もう一度同期するまで力行を送信しません。
- **韓国語、英語、日本語**: [翻訳ファイル](docs/guide/translate.ja.md)を追加すると、ほかの言語でも表示できます。
- **更新のお知らせ**: 新しい正式リリースがあると、起動時にお知らせします。

## 動作環境

| 区分 | 必要なもの |
| --- | --- |
| PC | Windows 10 バージョン2004以降またはWindows 11、x64 |
| コントローラー | TAITO SLPH-00051 + ELECOM JC-PS101USV(USB変換器) |
| Hmmsim Metro | 仮想COMポートのペア([SerialLoom](https://www.serialloom.com/download/)など) |
| JRETS 211系(実験的機能) | USB/IPドライバー(SerialLoomに付属)、Steam入力、管理者権限 |

実際のコントローラーで両方のゲームの動作を確認していますが、試した車両は多くありません。ほかの車両や、高速・長時間の運転は確認していません。確認した範囲は[テスト結果](docs/TESTS.md)(韓国語)にあります。

## ダウンロードと使い方

[GitHub Releases](https://github.com/hanabi-flex/MetroBridge/releases/latest)からダウンロードできます。

| 種類 | 説明 |
| --- | --- |
| ポータブル版(`.zip`) | 展開して`MetroBridge.exe`を実行します。 |
| インストール版(`.msix`) | スタートメニューに登録されます。v0.4.0から提供します。 |

- [使い方](docs/guide/usage.ja.md): インストール、ゲームへの接続、困ったときは
- [翻訳ファイルの作り方](docs/guide/translate.ja.md)
- [変更履歴](CHANGELOG.md)(韓国語)
- [既知の制限](docs/LIMITATIONS.md)(韓国語)

不具合の報告や機能の提案は[GitHubのIssue](https://github.com/hanabi-flex/MetroBridge/issues)へお寄せください。日本語でも構いません。

## ビルド

[.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)をインストールし、Windows PowerShellで実行します。Visual Studioは必要ありません。初回はNuGetパッケージとHIDMaestroをダウンロードするため、インターネット接続が必要です。

```powershell
.\build.ps1
```

自動テストと画面のテストが終わると、`dist`に次のファイルが作成されます。

- `MetroBridge`: そのまま実行できるプログラムフォルダー
- `MetroBridge-vバージョン-win-x64.zip`: ポータブル版
- `MetroBridge-vバージョン-win-x64.msix`: インストール版。署名するには`-CertificateThumbprint`と`-TimestampUrl`を指定します。自己署名証明書の場合は、利用者が登録する`MetroBridge.cer`も作成されます。署名のないファイルはWindowsにインストールできません。
- `tools`: 自動テストと診断コマンド

[docs](docs)にある開発用の資料は韓国語です。

## ライセンス

[MIT](LICENSE)。同梱している構成要素のライセンスは、プログラムフォルダーの`licenses`にあります。

MetroBridgeは個人が開発した非公式のプログラムであり、ゲームの開発元、TAITO、ELECOMとは関係ありません。
