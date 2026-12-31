# PC Status Monitor

Windows のローカル時刻と最大16項目の PC 状態を、`MonoTec.OpcUa.Client` で PLC に送信する Run Once アプリです。タスクスケジューラが1分ごとに起動します。時刻配列と状態3ワードの書き込みがすべて `Good` になったときだけ、PLC から読んだ `bPcHeartbeat` を反転します。詳しくは [設計仕様](../../docs/phase2-pc-status-monitor.md) を参照してください。

## Host／Core／Plugins

| プロジェクト | 責務 |
|---|---|
| `PcStatusMonitor` | 起動引数、設定の読み込み、Plugin の DI 登録、実行制御と終了処理。Publish と Installer の対象 |
| `PcStatusMonitor.Core` | Plugin 契約、時刻配列の定義検証、監視ビットの集約処理、OPC UA 配送、Serilog、名前付き Mutex |
| `PcStatusMonitor.Plugins` | Windows 時刻、PC 状態の収集、Windows サービス監視、ドライブ監視 |

Plugin を追加する場合は Core をプロジェクト参照し、監視センサーなら `IPcStatusProbe` を実装します。 `Type` で JSON の `Monitors[].Type` と照合し、`Configure` で項目固有の設定を検証します。Host の `HostPlugins.Register` で `services.AddSingleton<IPcStatusProbe, MyProbe>()` のように登録すると、その Type を JSON で選べます。時刻源や監視全体を差し替える Host は `IPcTimePlugin`／`IPcStatusPlugin` をそれぞれ1つ登録します。

時刻・監視 Plugin は送信用データを返します。Core が全項目を一括送信し、すべての結果が Good の場合にだけ Heartbeat を1回反転します。別の Host を運用する場合は、その実行プロジェクトを発行し、Installer のタスク名・配置先・Mutex 名などを分けてください。

Visual Studio では `PcStatusMonitor` をスタートアッププロジェクトにし、起動引数に `--config "C:\path\to\appsettings.json"` を指定して F5 を押します。同じ設定を使う定期タスクを止めた状態で検証してください。

## 構造体 NodeId

新規導入の [設定例](config/appsettings.example.json) は `stOpcUaReceive.stPcMonitor` のメンバーを使用します。上書きインストールでは、ウィザードの **Monitor settings** で **Switch default legacy PLC NodeIds to the structure members** を選ぶと、旧標準の NodeId を構造体用に更新できます。独自 NodeId が含まれる設定は、管理者権限で `%ProgramData%\mono-tec\PcStatusMonitor\config\appsettings.json` を開き、BrowseVariables で確認した値を `Nodes` に設定してください。

```json
"Nodes": {
  "DateTime": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stPcMonitor.auDateTime",
  "Status": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stPcMonitor.uStatus",
  "Enable": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stPcMonitor.uStatusEnable",
  "Error": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stPcMonitor.uStatusError",
  "Heartbeat": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stPcMonitor.bHeartbeat"
}
```

ログの `Write auPcDateTime` などは項目ラベルです。 `BadNodeIdUnknown` が出る場合は、ログに表示された実行用設定の `Nodes` と、同じ OPC UA 接続先の BrowseVariables に表示された `ExpandedNodeId` を照合してください。

## インストール

1. `MonoTec.PcStatusMonitor.Setup.exe` を管理者権限で実行します。新規インストールの既定先は `%ProgramFiles%\mono-tec\PcStatusMonitor` です。プログラムの旧配置先から移設する場合は、アンインストールしてから新しい既定先へインストールしてください。
2. ウィザードの **Log folder** と **Log retention** で、専用のログフォルダと保持日数（1〜365日）を指定します。既定のログフォルダは `%ProgramData%\mono-tec\PcStatusMonitor\logs`、保持日数は30日です。
3. `%ProgramData%\mono-tec\PcStatusMonitor\config\appsettings.json` を管理者権限で編集します。制御ファイルと PKI も `%ProgramData%\mono-tec\PcStatusMonitor` 配下に配置します。移行時は、新しい配置先にファイルがない場合に限り、以前のインストール先または旧 ProgramData の `appsettings.json` と `control\stop-request.flag` をコピーします。旧ログと PKI は元の場所に残ります。エンドポイントと5変数の NodeId を確認してください。`DateTimeLayout` のサンプルは年・月・日・時・分・秒・0・0の順です。
4. タスクスケジューラの `mono-tec PcStatusMonitor` を有効にします。初回は無効で登録され、更新インストールでは既存設定とタスクの有効状態が保たれます。旧名 `MonoTec PcStatusMonitor` が存在する場合は、新しい名前での登録が成功してから旧名の登録を解除します。有効化後にタスクを手動実行し、ログで書き込み結果と Heartbeat の反転を確認できます。

`DateTimeLayout` に指定できる値は `Year`、`Month`、`Day`、`Hour`、`Minute`、`Second`、`Millisecond`、`SundayZero`（日曜=0）、`MondayOne`（月曜=1）、`Zero` です。

タスクは Local Service (`S-1-5-19`) で1分ごとに実行します。実行中に次の起動時刻が来た場合は `IgnoreNew` が新規起動をスキップします。アプリ側も Windows の名前付き Mutex で多重起動を防ぎます。アンインストールはタスクを無効にし、実行中の処理が終わってから登録を解除します。設定、制御ファイル、ログ、PKI はアンインストール後も保持します。

## OPC UA の接続設定

### ローカルシミュレータ

新規インストール時の `appsettings.json` は、同じ PC 上の KV-STUDIO シミュレータ用です。`Connection` は次の設定です。シミュレータでの検証では、暗号化やユーザー認証を使用できない可能性があります。暗号化なし・匿名認証での接続は、隔離されたローカルシミュレータでの検証に限ります。

```json
{
  "Connection": {
    "EndpointUrl": "opc.tcp://localhost:4840",
    "TimeoutSeconds": 15,
    "SecurityMode": "None",
    "SecurityPolicy": "None",
    "AuthenticationMode": "Anonymous",
    "AllowUnencryptedLoopback": true
  }
}
```

時刻配列 `DateTimeLayout` の初期値は `［年、月、日、時、分、秒、0、0］` の順です。更新インストールでは既存の `appsettings.json` が保持されます。

### 実機

実機では、`EndpointUrl` を PLC の接続先に変更し、`SecurityMode` を `SignAndEncrypt`、`SecurityPolicy` を `Basic256Sha256`、`AuthenticationMode` を `UserName`、`AllowUnencryptedLoopback` を `false` に設定します。PLC に登録した `UserName` と `Password` を指定してください。暗号化通信とユーザー認証は実機検証で確認します。

1. KV STUDIO の OPC UA サーバー設定で `Basic256Sha256 / SignAndEncrypt` とユーザー名認証を有効にします。
2. PC Status Monitor のタスクを実行します。初回の接続処理では SDK が `%ProgramData%\mono-tec\PcStatusMonitor\pki` にクライアント証明書を作成します。`pki\certs` の公開証明書（`.der`）を PLC 側で信頼登録します。サーバーの公開証明書は指紋を別経路で照合して `pki\trusted\certs` に配置します。`pki\private` にある秘密鍵はクライアントで管理します。
3. タスクを再実行し、`OPC UA discovered endpoint` と `OPC UA session opened` を確認します。公開エンドポイントのモード、ポリシー、認証方式をログで確認できます。

| ログの結果 | 確認する設定 |
| --- | --- |
| `None / None` だけが公開される | エンドポイント URL、対象ポート、実機へのセキュリティ設定の反映 |
| `SignAndEncrypt / Basic256Sha256` はあるが `UserName` がない | 実機のユーザー名認証 |
| 条件は一致するが `BadCertificateUntrusted` などが出る | 双方の証明書の信頼、有効期限、サーバー証明書と接続先のホスト名 |
| `BadIdentityTokenRejected` や `BadUserAccessDenied` が出る | 認証情報とユーザーのアクセス権 |

アプリは設定に一致するエンドポイントを選びます。一致する候補がなければ接続を終了し、暗号化なしには自動で切り替えません。パスワードと秘密鍵はログに出力しません。

## 監視項目の設定

管理者権限で `%ProgramData%\mono-tec\PcStatusMonitor\config\appsettings.json` を開き、`Monitors` 内の項目を編集してください。保存した設定は **次回の定期実行**から読み込まれます。

- `Enabled` を `true` にすると監視し、`false` にすると無効になります。サンプルの監視項目は初期状態では無効です。
- `WindowsServiceMonitor` の `Settings.ServiceName` に Windows のサービス名を指定します。PostgreSQL の設定例は `postgresql-x64-17` です。
- インストーラの **Monitor settings** で、外付けストレージのドライブ文字を A～Z の1文字で選べます。 `DriveMonitor` が1件の場合に既存値が表示され、選択した値が `Settings.DriveLetter` に反映されます。複数件ある場合は、対象の `Bit` を確認して JSON で変更してください。
- ドライブ文字の変更は `Enabled` の値を保持します。監視を開始するには、対象の `DriveMonitor` を有効にしてください。

```json
{
  "Monitors": [
    { "Type": "WindowsServiceMonitor", "Bit": 0, "Enabled": true, "Settings": { "ServiceName": "postgresql-x64-17" } },
    { "Type": "DriveMonitor", "Bit": 1, "Enabled": true, "Settings": { "DriveLetter": "E" } }
  ]
}
```

`Bit` には項目ごとに異なる 0～15 の番号を指定します。有効なビットは `uPcStatusEnable` が ON になります。ドライブが利用可能なら `uPcStatus` が ON、未接続や準備未完了なら OFF です。アクセス拒否などで状態を取得できない場合は `uPcStatusError` が ON になります。Local Service から参照できるサービスやドライブを指定してください。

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
