# 翻訳ファイルの作り方

[한국어](translate.md) | [English](translate.en.md) | **日本語**

MetroBridgeには韓国語、英語、日本語が含まれています。JSONの翻訳ファイルを追加すると、プログラムをビルドし直さなくてもほかの言語で表示できます。

## 作成手順

フランス語(`fr-FR`)を例に説明します。

1. [en-US.json](../../src/lang/en-US.json)をダウンロードし、名前を`fr-FR.json`に変更します。ポータブル版の場合は、プログラムの`lang`フォルダーにあるファイルをコピーしても構いません。
2. メモ帳やコードエディターで開き、先頭の値を変更します。保存するときはUTF-8を使います。

   ```json
   {
     "formatVersion": 1,
     "locale": "fr-FR",
     "displayName": "Français",
     "strings": {
   ```

   | 項目 | 値 |
   | --- | --- |
   | `formatVersion` | `1`のままにします。 |
   | `locale` | 言語コード。ファイル名から`.json`を除いたものと同じにします。 |
   | `displayName` | 言語の一覧に表示する名前。空にはできません。 |
   | `strings` | 翻訳する文 |

3. `strings`で、コロンの右側の文を翻訳します。左側の名前はそのままにします。
4. ファイルを次のフォルダーに入れます。フォルダーがない場合は作成します。
   - ポータブル版: `MetroBridge.exe`と同じ場所にある`lang`フォルダー
   - インストール版: `%LocalAppData%\MetroBridge\lang`フォルダー。ポータブル版でも使え、新しいバージョンに替えてもファイルが残ります。
5. MetroBridgeを起動し直し、**設定** → **言語**で追加した言語を選びます。

## 翻訳の規則

| 項目 | 規則 |
| --- | --- |
| `{port}`のように波かっこで囲まれた名前 | 実際の値が入る場所です。翻訳したり削除したりしないでください。文の中で位置を変えることはできます。 |
| `"`と`\` | 文の中に入れるときは`\"`と`\\`と書きます。 |
| 行末のカンマ | 最後の文を除くすべての行に必要です。 |
| コメント | `//`や`/* */`は使えません。 |
| P0、B8、EB、PowerNotch、COM10などの名前 | 翻訳しません。 |

翻訳していない文、空の文、波かっこ内の名前が英語と異なる文は、英語で表示されます。そのため、一部だけの翻訳でも使えます。

同じ言語のファイルが両方のフォルダーにある場合は、`%LocalAppData%\MetroBridge\lang`のファイルを使います。

## 言語の一覧に表示されないとき

- ファイル名と`locale`が同じか確認します。
- `formatVersion`が引用符なしの`1`か確認します。
- JSONの文法を確認します。**Windows PowerShell**で次のコマンドを実行すると、誤りがある場合はエラーが表示されます。PowerShell 7は末尾のカンマとコメントをエラーにしないため、使わないでください。パスはファイルの場所に合わせて変更してください。

  ```powershell
  Get-Content "$env:LocalAppData\MetroBridge\lang\fr-FR.json" -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null
  ```

完成した翻訳は[GitHubのIssue](https://github.com/hanabi-flex/MetroBridge/issues)でお寄せください。
