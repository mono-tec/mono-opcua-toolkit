# PC Status Monitor

Windows のローカル時刻と最大16項目の PC 状態を、`MonoTec.OpcUa.Client` で PLC に送信する Run Once アプリです。タスクスケジューラが1分ごとに起動します。時刻配列と状態3ワードの書き込みがすべて `Good` になったときだけ、PLC から読んだ `bPcHeartbeat` を反転します。詳しくは [設計仕様](../../docs/phase2-pc-status-monitor.md) を参照してください。

## 必要なソフトウェア

- Visual Studio 2026（Community 版でも可）または Visual Studio Code。 [.NET と Visual Studio の対応表](https://learn.microsoft.com/ja-jp/dotnet/core/install/windows#net-versions-and-visual-studio)
- .NET 10 SDK
- Inno Setup 6
- KV-STUDIO と VT-STUDIO（シミュレータを利用できる評価版でも可）

## インストール

### Step 1. ソリューションを開く

Visual Studio でリポジトリ直下の `MonoTec.OpcUa.Client.slnx` を開きます。Visual Studio Code の場合はリポジトリのルートフォルダを開き、統合ターミナルで次の手順を実行します。

### Step 2. PcStatusMonitor を発行する

Visual Studio のソリューション エクスプローラーで `PcStatusMonitor` を右クリックし、**発行**を選びます。`FolderProfile` を使うと、`samples/PcStatusMonitor/bin/Release/net10.0/publish/` に発行されます。別の PC に .NET ランタイムを同梱して配布する場合は、発行設定で自己完結型と `win-x64` を選びます。Host の発行物にはプロジェクト参照先の Core と Plugins も含まれます。

Visual Studio Code の PowerShell ターミナルでは、リポジトリのルートからビルドと Windows x64 向け自己完結型の発行を実行できます。

```powershell
dotnet build samples/PcStatusMonitor/PcStatusMonitor.csproj -c Release
dotnet publish samples/PcStatusMonitor/PcStatusMonitor.csproj -c Release -r win-x64 --self-contained true -o samples/PcStatusMonitor/bin/Release/net10.0/publish
```

### Step 3. インストーラを作成して実行する

Inno Setup で [Installer/PcStatusMonitor.iss](Installer/PcStatusMonitor.iss) を開き、**Compile** を実行します。PowerShell でも、リポジトリのルートからコンパイルできます。Inno Setup のインストール先が異なる場合は `ISCC.exe` のパスを合わせてください。

```powershell
& 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' 'samples/PcStatusMonitor/Installer/PcStatusMonitor.iss'
```

既定の出力先は `samples/PcStatusMonitor/Installer/Output/MonoTec.PcStatusMonitor.Setup.exe` です。発行先を変更した場合は Inno Setup のプリプロセッサ定義 `PublishDir` を合わせます。 [Inno Setup の出力先の仕様](https://jrsoftware.org/inno-setup/documentation/topic_setup_outputdir.htm)

生成したインストーラを管理者権限で実行します。既定の配置先は `%ProgramFiles%\mono-tec\PcStatusMonitor` です。ウィザードでは **Log folder**、**Log retention**、**Monitor settings** を設定できます。旧配置先から移設する場合は、アンインストール後に新しい配置先へインストールしてください。

### Step 4. タスクの登録を確認する

Windows のタスクスケジューラを開き、タスク スケジューラ ライブラリで `mono-tec PcStatusMonitor` を確認します。初回インストールでは無効で登録されます。アプリの設定と PLC・HMI の起動を済ませてから、Step 7 で有効にします。

### Step 5. 設定ファイルを編集する

管理者権限で `C:\ProgramData\mono-tec\PcStatusMonitor\config\appsettings.json` を開きます。PostgreSQL サービスと外付けストレージの監視は初期状態で無効です。[監視項目の設定](#監視項目の設定) に従い、対象の `Enabled` を `true` にし、`ServiceName` と `DriveLetter` を検証する PC に合わせます。

[接続設定](#opc-ua-の接続設定) と [構造体 NodeId](#構造体-nodeid) を確認します。`DateTimeLayout` の初期値は年・月・日・時・分・秒・0・0の順です。保存した設定は次回のタスク実行時に読み込まれます。

### Step 6. PLC と HMI を起動する

サンプルリポジトリから対応する PLC・HMI プロジェクトを取得します。KV-STUDIO で PLC プロジェクト、VT-STUDIO で HMI プロジェクトを開き、シミュレータで稼働させます。 [PLC・HMI サンプル](https://github.com/mono-tec/mono-sample-keyence-opcua)

同じ PC での検証には [ローカルシミュレータ用の接続設定](#ローカルシミュレータ) を使用します。[実機の接続設定](#実機) では暗号化通信とユーザー認証を使用します。

### Step 7. タスクを有効にして動作を確認する

タスクスケジューラで `mono-tec PcStatusMonitor` を右クリックして **有効**を選びます。以降は Local Service で1分ごとに起動します。すぐに確認する場合は **実行**を選びます。PcStatusMonitor は Run Once 方式で、1回の送信処理が終わると終了します。

HMI の **Status Monitor** 画面で、両方の監視を有効にして監視対象が正常なときの表示を確認します。

| 確認項目 | 正常時の表示 |
|---|---|
| PC通信状態 | 正常 |
| PC最終受信時刻 | Windows のローカル時刻で更新 |
| PostgreSQL | 稼働中 |
| 外付けHDD | 接続中 |
| Status（HEX） | 3 |
| Enable（HEX） | 3 |
| Error（HEX） | 0 |

Heartbeat は PLC 内部の受信完了判定と通信タイムアウト監視に使用します。アプリケーションログでは Heartbeat の読み書き結果を、PLC の変数モニタでは正常送信ごとの値の反転を確認できます。HMI は通信状態と最終受信時刻を表示します。

### 更新・アンインストール時の動作

更新インストールでは既存の設定ファイルとタスクの有効状態が保持されます。`MonoTec PcStatusMonitor` という旧名のタスクは、新しいタスクの登録成功後に削除されます。設定の配置先を移行するときは、新しい配置先にファイルがない場合に、旧インストール先または旧 ProgramData から `appsettings.json` と `control\stop-request.flag` がコピーされます。旧ログと PKI は元の場所に残ります。

タスクの `IgnoreNew` とアプリの名前付き Mutex で多重起動を防ぎます。アンインストール時はタスクを無効にし、実行中の処理が終わってから登録を解除します。設定、制御ファイル、ログ、PKI は保持されます。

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

`DateTimeLayout` に指定できる値は `Year`、`Month`、`Day`、`Hour`、`Minute`、`Second`、`Millisecond`、`SundayZero`（日曜=0）、`MondayOne`（月曜=1）、`Zero` です。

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

管理者権限で `%ProgramData%\mono-tec\PcStatusMonitor\config\appsettings.json` を開き、`Monitors` 内の項目を編集してください。サービス名は Windows のサービス管理画面（`services.msc`）または PowerShell で確認できます。

```powershell
Get-Service -Name 'postgresql-x64-17'
```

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

## トラブルシューティング

| 現象 | 確認箇所 |
|---|---|
| PC通信状態が異常 | PLC またはシミュレータの起動、OPC UA 接続先、タスクの有効状態と実行結果 |
| PC最終受信時刻が更新されない | タスクの最終実行時刻、OPC UA の接続・書き込み結果、Heartbeat の反転 |
| PostgreSQL が不明 | PC通信状態、`Enabled`、`ServiceName`、サービスの稼働状態 |
| 外付けHDD が不明 | PC通信状態、`Enabled`、`DriveLetter`、Local Service からドライブを参照できるか |
| Enable が 0 | `Monitors[].Enabled`、PC通信状態。PLC サンプルは通信タイムアウト時に状態3ワードを0に初期化します |
| Error が 0 以外 | ログと `Bit` の割り当てを照合し、該当する監視対象の状態取得エラーを確認 |
| 設定変更が反映されない | タスクの「操作」の `--config` と、ログの `Using application settings` に表示されるパス |

## ログと終了コード

既定のログフォルダは `%ProgramData%\mono-tec\PcStatusMonitor\logs`、保持日数は30日（設定範囲は1～365日）です。その日の `pc-status-YYYYMMDD.log` を開くと、接続、書き込み、Heartbeat の読み書き、切断の OPC UA ステータスや異常を確認できます。ファイルは日単位で分かれ、指定した保持日数を超えたログを削除します。保存先と日数は `appsettings.json` と同じフォルダの `logging.json` に記録されます。変更はセットアップを再実行して指定できます。`logging.json` がない手動配置では、既定のログパスと `appsettings.json` の `LogRetentionDays` を使います。起動時に `appsettings.json` の読み込み先と設定エラーをログに記録します。`Opening OPC UA session` の次に接続エラーが出る場合は、ログに記録されたセキュリティポリシーと接続先の設定を照合します。`DateTimeLayout` が空のときはエラー `2` で終了します。

| コード | 意味 |
| --- | --- |
| `0` | 送信完了、または `control/stop-request.flag` によるスキップ |
| `1` | 通信・実行エラー |
| `2` | 引数・設定・ローカルファイルエラー |
| `3` | 多重起動によるスキップ |

## 単体実行

`config/appsettings.example.json` を実行用の `appsettings.json` にコピーして編集すると、タスクを使わずに1回だけ動作確認できます。ログフォルダに書き込めるアカウントで実行します。自動チェックもリポジトリのルートから実行できます。

```powershell
dotnet run --project samples/PcStatusMonitor -- --config "$env:ProgramData\mono-tec\PcStatusMonitor\config\appsettings.json"
dotnet run --project tests/PcStatusChecks
```

## 検証実績

2026年12月31日に、Host／Core／Plugins 構成での初回導入から KV-X シミュレータと VT-STUDIO での HMI 表示まで確認しました。タスクの1分周期実行で構造体メンバーへの書き込み、Windows 時刻の送信、PostgreSQL サービスと外付けストレージの監視、Heartbeat の更新を確認しました。 [検証記録](../../docs/verification/pc-status-monitor.md#2026-12-31-kv-x-シミュレータと-vt-studio-での結合試験)
