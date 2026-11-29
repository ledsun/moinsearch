# moinsearch

MoinMoin Wiki (1.9.11) を認証付きで検索する、Windows x64向けのコマンドラインツールです。

## 使用例

### 検索

標準出力へTSV形式（ページ名<TAB>URL）で出力します。

```powershell
moinsearch search "議事録"
# => 議事録2024年度<TAB>https://wiki.example.com/議事録2024年度
# => 議事録2025年度<TAB>https://wiki.example.com/議事録2025年度
```

### ページ取得

ページ本文はWiki記法を含む原文を出力します。

```
moinsearch get "https://wiki.example.com/議事録2025年度" > page.txt
```

引数には、検索結果に含まれるWikiのページURLを指定してください。
本文は `%LOCALAPPDATA%\moinsearch\cache` にWindows DPAPI（現在のユーザー）で暗号化して保存し、ページの更新頻度に応じて再確認します。

```powershell
moinsearch get "https://wiki.example.com/議事録2025年度" --refresh
moinsearch get "https://wiki.example.com/機密ページ" --no-cache
moinsearch cache clear
```

`--refresh` はWikiから再取得してキャッシュを更新します。`--no-cache` は読み書きともに行いません。再確認間隔は最終更新からの経過時間に応じて変わります。

| 最終更新からの経過時間 | 再確認間隔 |
| --- | --- |
| 1日未満 | 5分 |
| 1日以上30日未満 | 1時間 |
| 30日以上180日未満 | 12時間 |
| 180日以上 | 7日 |

キャッシュの期限切れは再確認を意味し、ファイル削除は `cache clear` で行います。本文とメタデータはDPAPIで現在のWindowsユーザーに紐づけて暗号化しますが、同じユーザーとして動くプログラムからは読み出せます。アクセス権の変更をすぐ反映したいページでは `--no-cache` を使ってください。

### バージョン表示

設定ファイルやWikiへの通信なしで、実行ファイルのバージョンを表示します。

```powershell
moinsearch --version
# => moinsearch 0.0.6
```

### 更新

GitHub Releasesの最新版を確認し、新しいバージョンがあればダウンロードして更新します。
更新先のフォルダーに書き込み権限が必要です。

```powershell
moinsearch self-update
```

最新版の場合は「最新です」と表示して終了します。更新時は実行中のプロセス終了後に置き換えます。

## AIエージェント向けスキル

検索結果からのページ選択や、取得したWiki本文の扱いなど、AIエージェント向けの手順は [`.github/skills/moinsearch/SKILL.md`](.github/skills/moinsearch/SKILL.md) を参照してください。CLIの使い方・設定は本READMEを参照します。

## 対応環境

- 対応OS: Windows x64
- Native AOT ビルドしているため、実行に .NET ランタイムは必要はありません
- [GitHub Releases](https://github.com/ledsun/moinsearch/releases) からビルド済みexeをダウンロードできます


## 設定ファイル（`.moinsearch.toml`）

設定ファイルはユーザーのホームディレクトリ直下の `.moinsearch.toml` です。
Windowsでは `%USERPROFILE%\.moinsearch.toml`です。
通常は `C:\Users\<ユーザー名>\.moinsearch.toml` です。
カレントディレクトリの設定ファイルは読み込みません。

```toml
url = "https://wiki.example.com/"
username = "YourWikiName"
```

| 項目 | 説明 | 必須 |
| --- | --- | --- |
| `url` | Wiki のベースURL<br>HTTPS必須<br>ユーザー名・パスワードの埋め込み、クエリ文字列、フラグメント (`#...`) を含めない | はい |
| `username` | WikiName | はい |

パスワードは設定ファイルに書かず、Windows Credential Managerに保存します。初回の `search` 実行時にパスワードが未登録であれば入力を求められ、Wikiへの認証に成功した場合だけ保存されます。初回検索前の登録や変更には次を実行してください。

```powershell
moinsearch auth set
```

Credential ManagerにはWikiのURLごとに保存されます。

## 終了コード

| 終了コード | 意味 |
| --- | --- |
| 0 | 成功（0件ヒットを含む）、または `--help` / `--version` 表示 |
| 1 | 通信・サーバー応答・応答解析などの実行エラー |
| 2 | 引数エラー・設定エラー |
| 3 | 明確に判別できたWiki認証失敗 |
| 130 | ユーザーによるキャンセル（Ctrl+C） |
