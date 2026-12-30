# PC Status Monitor

Windows のローカル時刻と最大16項目の PC 状態を、`MonoTec.OpcUa.Client` で PLC に送信する Run Once アプリです。タスクスケジューラが1分ごとに起動します。時刻配列と状態3ワードの書き込みがすべて `Good` になったときだけ、PLC から読んだ `bPcHeartbeat` を反転します。詳しくは [設計仕様](../../docs/phase2-pc-status-monitor.md) を参照してください。

## インストール

1. `MonoTec.PcStatusMonitor.Setup.exe` を管理者権限で実行します。新規インストールの既定先は `%ProgramFiles%\mono-tec\PcStatusMonitor` です。更新時は以前のインストール先を引き継ぎます。旧パスから移設する場合は、アンインストールしてから新しい既定先へインストールしてください。ProgramData の設定、ログ、PKI は引き継がれます。
2. ウィザードの **Log folder** と **Log retention** で、専用のログフォルダと保持日数（1〜365日）を指定します。既定の保存先は `C:\ProgramData\mono-tec\PcStatusMonitor\logs`、保持日数は30日です。
3. `%ProgramData%\mono-tec\PcStatusMonitor\config\appsettings.json` を管理者権限で編集します。従来の `%ProgramData%\MonoTec\PcStatusMonitor\config\appsettings.json` が存在し、新しい配置先に設定がない場合は、従来のデータ配置先を使います。PLC のエンドポイントと5変数の NodeId を確認し、`DateTimeLayout` に `auPcDateTime[0..7]` と同じ順序で8項目を指定します。サンプルでは配列順を空にしているため、入力するまで通信を開始できません。
4. タスクスケジューラの `mono-tec PcStatusMonitor` を有効にします。初回は無効で登録され、更新インストールでは既存設定とタスクの有効状態が保たれます。 旧名 `MonoTec PcStatusMonitor` が存在する場合は、新しい名前での登録が成功してから旧名の登録を解除します。有効化後にタスクを手動実行し、ログで書き込み結果と Heartbeat の反転を確認できます。

`DateTimeLayout` に指定できる値は `Year`、`Month`、`Day`、`Hour`、`Minute`、`Second`、`Millisecond`、`SundayZero`（日曜=0）、`MondayOne`（月曜=1）、`Zero` です。KV-X500 シミュレータを同じ PC で使用するときは、必要に応じて `Connection.AllowUnencryptedLoopback` を `true` に設定します。実機で暗号化を用いる場合は、タスクの実行アカウントで OPC UA 証明書の信頼が設定されていることを確認してください。

タスクは Local Service (`S-1-5-19`) で1分ごとに実行します。実行中に次の起動時刻が来た場合は `IgnoreNew` が新規起動をスキップします。アプリ側も Windows の名前付き Mutex で多重起動を防ぎます。アンインストールはタスクを無効にし、実行中の処理が終わってから登録を解除します。ProgramData の設定、ログ、PKI は保持します。

## 外付け HDD の設定

タスクを無効にし、処理が終わってから `appsettings.json` の `Monitors` 内にある `DriveMonitor` 項目を編集します。例は外付け HDD が `E:` に割り当てられ、ビット1が空いている場合です。`DriveLetter` にはコロンやバックスラッシュを付けず、1文字を指定します。

```json
{
  "Type": "DriveMonitor",
  "Bit": 1,
  "Enabled": true,
  "Settings": { "DriveLetter": "E" }
}
```

タスクを再度有効にし、接続・取り外し後の次回実行で結果を確認します。設定したドライブが利用可能なら `uPcStatus` の割当ビットが ON、未接続・準備未完了なら OFF になります。アクセス拒否などで取得できなければ `uPcStatusError` が ON になります。有効な項目は `uPcStatusEnable` が ON です。ドライブ文字はボリューム識別子の代わりに使うため、同じ文字に別のドライブを割り当てるとそのドライブを監視します。Local Service からアクセスできるサービスやドライブを指定してください。無効な項目も含め、ビットの重複は設定エラーになります。

## ログと終了コード

Serilog が選択したフォルダの `pc-status-YYYYMMDD.log` に接続、各ノードの書き込み結果、Heartbeat の読み書き、切断の OPC UA ステータスと異常を記録します。ファイルは日単位で分かれ、指定した保持日数を超えたログを削除します。保存先と日数は `appsettings.json` と同じフォルダの `logging.json` に記録されます。変更はセットアップを再実行して指定できます。`logging.json` がない手動配置では、既定のログパスと `appsettings.json` の `LogRetentionDays` を使います。起動時に `appsettings.json` の読み込み先と設定エラーをログに記録します。ログが見つからない場合は、タスクの「状態」「前回の実行結果」「操作」の `--config` パスを確認します。旧インストールからの更新では旧配置先のパスが指定される場合があります。`DateTimeLayout` が空のときはエラー `2` で終了します。

| コード | 意味 |
| --- | --- |
| `0` | 送信完了、または `control/stop-request.flag` によるスキップ |
| `1` | 通信・実行エラー |
| `2` | 引数・設定・ローカルファイルエラー |
| `3` | 多重起動によるスキップ |

## ビルドと単体実行

リポジトリのルートで Windows x64 向けに自己完結型で発行し、Inno Setup で `Installer/PcStatusMonitor.iss` をコンパイルします。別の発行先を使う場合は Inno Setup のプリプロセッサ定義 `PublishDir` で指定できます。

```powershell
dotnet publish samples/PcStatusMonitor -c Release -r win-x64 --self-contained true -o samples/PcStatusMonitor/bin/Release/net10.0/publish
& 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' samples/PcStatusMonitor/Installer/PcStatusMonitor.iss
dotnet run --project tests/PcStatusChecks
```

`config/appsettings.example.json` を実行用の `appsettings.json` にコピーして設定すれば、タスクを使わずに1回だけ実行できます。ProgramData のログフォルダに書き込めるアカウントで実行してください。

```powershell
dotnet run --project samples/PcStatusMonitor -- --config "$env:ProgramData\mono-tec\PcStatusMonitor\config\appsettings.json"
```

[検証記録](../../docs/verification/pc-status-monitor.md)
