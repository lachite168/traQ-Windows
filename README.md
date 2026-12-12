# traQ-Windows

[traQ](https://github.com/traPtitech/traQ) の WinUI 3 クライアントです。Windows 11、.NET 10 SDK、VS Code の C# と WinApp 拡張機能を使用します。

## 開発

VS Code でこのフォルダーを開き、F5 から **traQ-Windows (ローカル開発)** を選択します。PowerShell からも起動できます。

```powershell
winapp run .\traQ-Windows.csproj -p WindowsPackageType=None -p WindowsAppSDKSelfContained=true
```

MSIX のパッケージ ID を使った起動を確認する場合は **traQ-Windows (MSIX)** を選択します。開発用パッケージを登録できる Windows 環境が必要です。

起動画面でサーバーの URL と traQ ID・パスワードを入力します。既定のサーバーは `https://q.trap.jp` です。入力したパスワードと Cookie はファイルに保存しません。ブラウザーの外部認証とログイン状態の引き継ぎは未対応です。

## 実装範囲

- チャンネルツリー、絞り込み、未読表示と既読化、既存および新規 DM
- 履歴の追加取得、投稿・編集・削除、スタンプ、ピン留め
- 本文検索と、検索結果から該当メッセージ付近への移動
- ファイルの添付と保存、会話ごとのメモリ内下書き
- WebSocket による閲覧中の会話の更新と再接続、切断中の REST による更新

本文はテキストとして描画し、traQ の埋め込みを表示名と添付操作に変換します。Markdown の完全な描画、スレッド専用画面、Qall、Windows 通知、チャンネル管理は未実装です。

## 設計

| 場所 | 責務 |
| --- | --- |
| `Traq/` | API v3 の DTO、Cookie セッション、REST、WebSocket、チャンネルのパスと埋め込みの解釈 |
| `Views/` | サインイン・チャンネル一覧・会話ペイン、ダイアログ、ファイル選択。履歴のページングとマージは `Timeline` が保持 |
| `MainPage.*` | セッションと選択中の会話のライフサイクル、ビュー間の調整、ユーザー操作 |

読み込みは会話の切替時にキャンセルし、応答の反映前に選択中の会話を確認します。送信先は送信開始時に確定し、編集中の下書きは会話ごとに保持します。送信がタイムアウトした場合は自動で再送せず、履歴を確認できるようにします。

履歴は時刻と同時刻内のオフセットでページングし、メッセージ ID で重複を除きます。WebSocket のイベントを受けたら API から内容を取得し、再接続時には最新ページを再取得します。更新の欠落が最新ページの範囲を超える場合は、最新ページから履歴を再構築します。

添付ファイルは送信時にアップロードし、保存時はダウンロード完了後に選択先へ移動します。メッセージ本文は XAML や HTML として評価しません。

API の仕様は [traQ v3 OpenAPI](https://github.com/traPtitech/traQ/blob/master/docs/v3-api.yaml) を参照しています。
