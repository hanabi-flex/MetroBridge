# 번역 파일 만들기

**한국어** | [English](translate.en.md) | [日本語](translate.ja.md)

MetroBridge에는 한국어, 영어, 일본어가 들어 있습니다. JSON 번역 파일을 추가하면 프로그램을 다시 빌드하지 않고 다른 언어로 표시할 수 있습니다.

## 만드는 방법

프랑스어(`fr-FR`)를 예로 듭니다.

1. [en-US.json](../../src/lang/en-US.json)을 내려받아 `fr-FR.json`으로 이름을 바꿉니다. 포터블형이라면 프로그램의 `lang` 폴더에 있는 파일을 복사해도 됩니다.
2. 메모장이나 코드 편집기로 열고 맨 위의 값을 바꿉니다. 저장할 때는 UTF-8을 사용합니다.

   ```json
   {
     "formatVersion": 1,
     "locale": "fr-FR",
     "displayName": "Français",
     "strings": {
   ```

   | 항목 | 값 |
   | --- | --- |
   | `formatVersion` | `1`을 그대로 둡니다. |
   | `locale` | 언어 코드. 파일 이름에서 `.json`을 뺀 것과 같아야 합니다. |
   | `displayName` | 언어 목록에 표시할 이름. 비워 둘 수 없습니다. |
   | `strings` | 번역할 문구 |

3. `strings`에서 콜론 오른쪽의 문구를 번역합니다. 왼쪽의 이름은 그대로 둡니다.
4. 파일을 다음 폴더에 넣습니다. 폴더가 없으면 새로 만듭니다.
   - 포터블형: `MetroBridge.exe` 옆의 `lang` 폴더
   - 설치형: `%LocalAppData%\MetroBridge\lang` 폴더. 포터블형에서도 쓸 수 있으며, 새 버전으로 바꿔도 파일이 남습니다.
5. MetroBridge를 다시 시작하고 **설정** → **언어**에서 추가한 언어를 고릅니다.

## 번역 규칙

| 항목 | 규칙 |
| --- | --- |
| `{port}`처럼 중괄호로 묶은 이름 | 실제 값이 들어갈 자리입니다. 번역하거나 지우지 않습니다. 문장 안에서 위치는 바꿀 수 있습니다. |
| `"`와 `\` | 문구 안에 넣으려면 `\"`와 `\\`로 적습니다. |
| 줄 끝의 쉼표 | 마지막 문구를 뺀 모든 줄에 필요합니다. |
| 주석 | `//`나 `/* */`는 쓸 수 없습니다. |
| P0, B8, EB, PowerNotch, COM10 같은 이름 | 번역하지 않습니다. |

번역하지 않은 문구, 빈 문구, 중괄호 안의 이름이 영어와 다른 문구는 영어로 표시됩니다. 그래서 일부만 번역해도 사용할 수 있습니다.

같은 언어의 파일이 두 폴더에 모두 있으면 `%LocalAppData%\MetroBridge\lang`의 파일을 사용합니다.

## 언어 목록에 나오지 않을 때

- 파일 이름과 `locale`이 같은지 확인합니다.
- `formatVersion`이 따옴표 없는 `1`인지 확인합니다.
- JSON 문법을 확인합니다. **Windows PowerShell**에서 아래 명령을 실행하면 틀린 곳이 있을 때 오류가 나옵니다. PowerShell 7은 마지막 쉼표와 주석을 오류로 알리지 않으므로 쓰지 마세요. 경로는 파일이 있는 곳으로 바꿉니다.

  ```powershell
  Get-Content "$env:LocalAppData\MetroBridge\lang\fr-FR.json" -Raw -Encoding UTF8 | ConvertFrom-Json | Out-Null
  ```

완성한 번역은 [GitHub 이슈](https://github.com/hanabi-flex/MetroBridge/issues)로 보내 주세요.
