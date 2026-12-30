# PC Status Monitor

Windows のローカル時刻と最大16項目の PC 状態を、`MonoTec.OpcUa.Client` で PLC に送信する Run Once アプリです。タスクスケジューラが1分ごとに起動します。時刻配列と状態3ワードの書き込みがすべて `Good` になったときだけ、PLC から読んだ `bPcHeartbeat` を反転します。詳しくは [設計仕様](../../docs/phase2-pc-status-monitor.md) を参照してください。

## インストール

1. `MonoTec.PcStatusMonitor.Setup.exe` を管理者権限で実行します。新規インストールの既定先は `%ProgramFiles%\mono-tec\PcStatusMonitor` です。プログラムの旧配置先から移設する場合は、アンインストールしてから新しい既定先へインストールしてください。
2. ウィザードの **Log folder** と **Log retention** で、専用のログフォルダと保持日数（1〜365日）を指定します。既定のログフォルダは `%ProgramData%\mono-tec\PcStatusMonitor\logs`、保持日数は30日です。
3. `%ProgramData%\mono-tec\PcStatusMonitor\config\appsettings.json` を管理者権限で編集します。制御ファイルと PKI も `%ProgramData%\mono-tec\PcStatusMonitor` 配下に配置します。移行時は、新しい配置先にファイルがない場合に限り、以前のインストール先または旧 ProgramData の `appsettings.json` と `control\stop-request.flag` をコピーします。旧ログと PKI は元の場所に残ります。エンドポイントと5変数の NodeId を確認してください。`DateTimeLayout` のサンプルは年・月・日・時・分・秒・0・0の順です。
4. タスクスケジューラの `mono-tec PcStatusMonitor` を有効にします。初回は無効で登録され、更新インストールでは既存設定とタスクの有効状態が保たれます。旧名 `MonoTec PcStatusMonitor` が存在する場合は、新しい名前での登録が成功してから旧名の登録を解除します。有効化後にタスクを手動実行し、ログで書き込み結果と Heartbeat の反転を確認できます。

`DateTimeLayout` に指定できる値は `Year`、`Month`、`Day`、`Hour`、`Minute`、`Second`、`Millisecond`、`SundayZero`（日曜=0）、`MondayOne`（月曜=1）、`Zero` です。

タスクは Local Service (`S-1-5-19`) で1分ごとに実行します。実行中に次の起動時刻が来た場合は `IgnoreNew` が新規起動をスキップします。アプリ側も Windows の名前付き Mutex で多重起動を防ぎます。アンインストールはタスクを無効にし、実行中の処理が終わってから登録を解除します。設定、制御ファイル、ログ、PKI はアンインストール後も保持します。

## OPC UA の暗号化とユーザー認証

新規インストールの `config/appsettings.json` は、同一 PC の検証用サーバーに `SignAndEncrypt`、`Basic256Sha256`、`UserName` で接続する設定です。更新インストールでは既存の `appsettings.json` が優先されるため、以前の設定を使っている端末では管理者権限で `Connection` を編集します。

```json
{
  "Connection": {
    "EndpointUrl": "opc.tcp://localhost:4840",
    "TimeoutSeconds": 15,
    "SecurityMode": "SignAndEncrypt",
    "SecurityPolicy": "Basic256Sha256",
    "AuthenticationMode": "UserName",
    "UserName": "opcua_client",
    "Password": "<検証用ユーザーに設定したパスワード>"
  }
}
```

インストーラ同梱のユーザー名とパスワードは公開検証用です。実運用では専用の認証情報に変更してください。`AuthenticationMode` が `Anonymous` の場合、`UserName` と `Password` は省略できます。従来の `AllowUnencryptedLoopback` はループバックでの匿名検証に使用できます。`UserName` には `SignAndEncrypt` が必要です。

1. KV STUDIO の OPC UA サーバー設定で、対象ポートの `Basic256Sha256 / SignAndEncrypt` を有効にし、ユーザー認証と検証用ユーザーを設定します。接続先が現在の KV-X500 シミュレータであることを確認し、変更した設定をシミュレータに反映します。
2. PC Status Monitor のタスクを実行します。初回の接続処理では SDK が `%ProgramData%\mono-tec\PcStatusMonitor\pki` にクライアント証明書を作成します。`pki\certs` に生成されたクライアントの公開証明書（`.der`）をサーバー側で信頼登録します。サーバーの公開証明書は、指紋を別経路で照合して `pki\trusted\certs` に配置します。`pki\private` は秘密鍵の保管場所です。インストーラは設定と PKI のアクセス権を管理者・SYSTEM・Local Service に付与し、更新時は既存ファイルを保持します。
3. タスクを再実行し、`OPC UA discovered endpoint` と `OPC UA session opened` を確認します。公開エンドポイントのアドレス・モード・ポリシー・認証方式が記録されます。パスワードと秘密鍵はログに含まれません。

| ログの結果 | 切り分け |
| --- | --- |
| `None / None` だけが公開される | 設定の反映先、対象ポート、シミュレータと KV STUDIO のバージョンを確認します。実機とシミュレータの公開内容は実際の一覧で比較します。 |
| `SignAndEncrypt / Basic256Sha256` はあるが `UserName` がない | サーバー側のユーザー名認証の設定と設定反映を確認します。 |
| 3条件が一致するが `BadCertificateUntrusted` などが出る | クライアント／サーバー双方の信頼設定、証明書の有効期限、サーバー証明書と接続先のホスト名を確認します。 |
| `BadIdentityTokenRejected` や `BadUserAccessDenied` が出る | ユーザー名とパスワード、ユーザーのアクセス権を確認します。 |

一致するエンドポイントがなければ、その回の処理は接続を中止します。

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

Serilog が選択したフォルダの `pc-status-YYYYMMDD.log` に接続、各ノードの書き込み結果、Heartbeat の読み書き、切断の OPC UA ステータスと異常を記録します。ファイルは日単位で分かれ、指定した保持日数を超えたログを削除します。保存先と日数は `appsettings.json` と同じフォルダの `logging.json` に記録されます。変更はセットアップを再実行して指定できます。`logging.json` がない手動配置では、既定のログパスと `appsettings.json` の `LogRetentionDays` を使います。起動時に `appsettings.json` の読み込み先と設定エラーをログに記録します。ログが見つからない場合は、タスクの「状態」「前回の実行結果」「操作」の `--config` パスを確認します。`Opening OPC UA session` の次に接続エラーが出る場合は、ログに記録されたセキュリティポリシーと接続先の設定を照合します。`DateTimeLayout` が空のときはエラー `2` で終了します。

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

`config/appsettings.example.json` を実行用の `appsettings.json` にコピーして設定すれば、タスクを使わずに1回だけ実行できます。設定したログフォルダに書き込めるアカウントで実行してください。

```powershell
dotnet run --project samples/PcStatusMonitor -- --config "$env:ProgramData\mono-tec\PcStatusMonitor\config\appsettings.json"
```

[検証記録](../../docs/verification/pc-status-monitor.md)
