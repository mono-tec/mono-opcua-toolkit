# MonoMaint OPC UA

.NET 10 と Blazor を使った OPC UA 保守管理アプリケーションのサンプルです。同梱の CSV マスタ取り込み Plugin では、入力を検証してプレビューを表示し、操作ボタンで PLC のマスタを更新します。

開発用 Host の F5 起動は [Visual Studio の手順](#visual-studio-で起動する)、設備 PC への導入は [インストール](#インストール)、新しい CSV 定義の追加は [マスタの定義と追加](#マスタの定義と追加) を参照してください。

## 必要なソフトウェア

- Visual Studio 2026（Community 版でも可）または Visual Studio Code。Visual Studio には ASP.NET と Web 開発ワークロードを追加します。 [.NET と Visual Studio の対応表](https://learn.microsoft.com/ja-jp/dotnet/core/install/windows#net-versions-and-visual-studio)
- .NET 10 SDK
- Inno Setup 6
- Windows のメモ帳と PowerShell（インストール済み設定の編集とサービスの操作に使用）
- KV-STUDIO と VT-STUDIO（シミュレータを利用できる評価版でも可）

## インストール

### Step 1. ソリューションを開く

Visual Studio でリポジトリ直下の `MonoTec.OpcUa.Client.slnx` を開きます。Visual Studio Code の場合はリポジトリのルートフォルダを開き、統合ターミナルで次の手順を実行します。

### Step 2. MonoMaint.Host.OpcUa を発行する

ソリューション エクスプローラーで `MonoMaint.Host.OpcUa` を右クリックして **発行**を開き、`FolderProfile` を選びます。Windows x64 向けの自己完結型で発行され、Host と依存する Plugin が含まれます。発行先は `samples/MonoMaintOpcUa/src/Hosts/MonoMaint.Host.OpcUa/bin/Release/net10.0/publish/` です。

Visual Studio Code の PowerShell ターミナルでは、リポジトリのルートから発行します。以下は .NET 10.0.13 を使用した検証時のコマンドです。

~~~powershell
dotnet publish samples/MonoMaintOpcUa/src/Hosts/MonoMaint.Host.OpcUa -c Release -p:PublishProfile=FolderProfile -p:RuntimeFrameworkVersion=10.0.13
~~~

### Step 3. インストーラを作成して実行する

Inno Setup で [Installer/MonoMaintOpcUa.iss](Installer/MonoMaintOpcUa.iss) を開き、**Compile** を実行します。PowerShell でコンパイルする場合は、リポジトリのルートから実行し、必要に応じて `ISCC.exe` のパスを合わせます。

~~~powershell
& 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' 'samples/MonoMaintOpcUa/Installer/MonoMaintOpcUa.iss'
~~~

生成された `samples/MonoMaintOpcUa/artifacts/installer/MonoMaintOpcUa-Setup.exe` を管理者権限で実行し、初期値を導入環境に合わせます。

| 項目 | 初期値 |
|---|---|
| Web 待受アドレス | `localhost` |
| Web ポート | `8080` |
| OPC UA 接続先 | `opc.tcp://localhost:4840` |
| ログ保持日数 | 30日 |

[Network options](#network-options) で、ローカルシミュレータの非暗号化 OPC UA 接続や、必要な場合の LAN への Web 公開を選びます。実機向けのユーザー名・パスワードは Step 6、証明書の信頼設定は [実機への初回接続手順](#kv-8000-実機への初回接続) を参照してください。 [シミュレータ・実機の接続設定例](#opc-ua-接続設定)

### Step 4. Windows サービスの登録を確認する

`services.msc` を開き、表示名 **mono-tec MonoMaint OPC UA** が「実行中」であることを確認します。サービス名は `MonoMaintOpcUa` です。インストーラが LocalService で登録・開始し、スタートアップの種類を自動（遅延開始）に設定します。

### Step 5. ブラウザからアクセスする

既定の URL は [http://localhost:8080/](http://localhost:8080/) です。インストール時に待受アドレスまたはポートを変更した場合は、その値で開きます。Blazor アプリが表示されたら、メニューの **CSV マスタ取り込み**を開きます。

### Step 6. 設定ファイルを確認する

Installer は初回に `C:\ProgramData\mono-tec\MonoMaintOpcUa\config\appsettings.json` を作成します。ファイルがすでにある場合は、更新インストールでも既存の内容を保持します。PLC を構造体化したときや接続条件を変えたときは、使用中の項目を手作業で変更します。

1. スタートメニューで「メモ帳」を検索し、右クリックして **管理者として実行**します。**ファイル → 開く**で上記の `appsettings.json` を指定します。ファイルが一覧に出ない場合は「すべてのファイル」を選びます。編集前に元のファイルをバックアップします。
2. `Connection` で OPC UA 接続先とセキュリティ・認証を設定し、`Plugins:MasterImport:Masters` でマスタ、CSV 入力形式、列のマッピング、PLC 転送先を指定します。複数マスタの追加方法も確認できます。 [マスタの定義と追加](#マスタの定義と追加)
3. 旧グローバル変数から移行する場合は、対象マスタの配列とハンドシェイクの5つの NodeId を、BrowseVariables で確認した構造体メンバーの値に変更します。 [標準の構造体メンバー](#サンプルの-plc-構造体メンバー) · [旧形式の設定と移行方法](#nodeid-と既存設定)
4. **名前を付けて保存**で文字コードを **UTF-8** にし、元の `appsettings.json` に保存します。必要ならファイルの種類を「すべてのファイル」にし、拡張子が `.json` になっていることを確認します。
5. 管理者 PowerShell で `Restart-Service -Name MonoMaintOpcUa` を実行します。サービス管理画面からの再起動も可能です。起動ログの `Application settings` で読み込まれたファイルを確認します。 [サービスと Web ポート](#サービスと-web-ポート)

### Step 7. PLC・HMI と動作を確認する

PLC・HMI サンプルを取得し、KV-STUDIO と VT-STUDIO で対応プロジェクトを開きます。シミュレータ等で稼働させ、HMI の **OPC UA Master Monitor** 画面を開きます。 [PLC・HMI サンプルリポジトリ](https://github.com/mono-tec/mono-sample-keyence-opcua)

1. CSV マスタ取り込み画面で対象マスタを選びます。
2. [master-normal.csv](samples/master-normal.csv) を選び、**取り込む**を押して検証結果、件数、プレビューを確認します。
3. **PLC へ転送**を押し、「7件の更新が完了しました。」と表示されることを確認します。
4. HMI で確定済みマスタの件数、更新状態、データを確認します。1,000件、件数縮小、異常系の確認は [結合検証チェックリスト](#結合検証チェックリスト) を参照してください。

## プロジェクト構成

| プロジェクト | 責務 |
|---|---|
| MonoMaint.Host.OpcUa | Blazor の共通画面とナビゲーション、Plugin の登録、共通 OPC UA 接続、設定、ログ、Windows サービス |
| MonoMaint.Abstractions / MonoMaint.Core | 既存 MonoMaint の Plugin 契約、メタデータ、検出、レジストリ |
| MonoMaint.Plugin.MasterImport | CSV の仕様、入力チェック、プレビュー、PLC の変数定義、転送手順と結果表示 |
| tests/MasterImportChecks | CSV 検証と模擬 PLC による転送試験 |
| Installer | Inno Setup の Windows サービス用 Installer |

Plugin を追加する場合は、Razor Class Library で画面と機能を実装し、既存の Plugin 契約でメニュー名・ルートを宣言します。Host で DI とアセンブリを明示的に登録すると、画面ルートとメニューが追加されます。NodeId、PLC データ型、転送手順は各 Plugin が所有します。共通の接続設定と証明書管理は、Host から注入される MonoTec.OpcUa.Client を使います。

## Visual Studio で起動する

1. .NET 10 SDK と ASP.NET／Web 開発ワークロードを備えた Visual Studio で、リポジトリルートの MonoTec.OpcUa.Client.slnx を開きます。
2. NuGet パッケージを復元します。共通 OPC UA Client は同じソリューションのプロジェクトを参照します。
3. MonoMaint.Host.OpcUa をスタートアップ プロジェクトに設定して F5 を押します。ブラウザで http://localhost:8080/ を開き、「CSV マスタ取り込み」を選択します。
4. 開発用設定は %LOCALAPPDATA%\mono-tec\MonoMaintOpcUa\config\appsettings.json に初回生成されます。個別の検証環境を使う場合は --data-dir に絶対パスを指定してください。設定変更は Host 再起動後に反映されます。

## CSV と PLC 転送

「対象マスタ」を選び、画面に表示された形式の UTF-8 CSV を取り込みます。有効なマスタが1種類なら自動的に選択されます。マスタを切り替えると、選択済みファイル、取込データ、検証結果、転送結果がクリアされます。取り込みや転送の実行中は切り替えられません。

サンプルマスタでは Excel マクロで全件を確認して `No,Value` 形式の CSV を出力します。Blazor のプレビューは、転送前に取り込み件数と先頭行を確認するためのものです。入力チェックは CSV の全行を対象とします。

| 項目 | 条件 |
|---|---|
| 形式 | UTF-8（BOM 可）、ヘッダーは No,Value、各行2列 |
| 件数 | 1～1,000件、ファイルは128 KiBまで |
| No | 1～取り込み件数の連番。並べ替えて PLC 配列の位置に対応。欠番・重複はエラー |
| Value | 半角英数字1～5文字。空欄、空白、記号、全角文字はエラー |

[samples/master-normal.csv](samples/master-normal.csv) は7件、[samples/master-1000.csv](samples/master-1000.csv) は1,000件の検証用です。「取り込む」で件数と入力チェック結果を確認し、プレビューには先頭5件（既定）を表示します。表示件数は実行用設定の `Plugins:MasterImport:PreviewRowLimit`（1～1,000、既存設定で省略時は5）で変更できます。取り込み件数が設定値を下回る場合は全件を表示します。PLC には表示件数にかかわらず取り込んだ全件を転送します。PLC が更新可能であることを確認して「PLC へ転送」を押します。入力エラーがあると転送できません。

### マスタの定義と追加

`appsettings.json` の `Plugins:MasterImport:Masters` に定義を追加し、Host を再起動します。Windows サービスでは [Step 6 の本番設定パス](#step-6-設定ファイルを確認する) を使います。最初の項目を複製し、`Id` と `DisplayName` を変更してから、入力列・マッピング・PLC の NodeId を設定できます。[設定例](src/Hosts/MonoMaint.Host.OpcUa/config/appsettings.example.json)

| セクション | 設定 |
|---|---|
| マスタ情報 | `Id` は大文字・小文字を区別せず一意。 `DisplayName` は選択欄の表示名、`Description` は説明、`Enabled` は有効・無効 |
| `Csv` | `HasHeader` はヘッダーの有無。ありの場合は `Columns` の名前・順序と一致させる。 `Encoding` は `UTF-8`、`MaxRows` は1～1,000 |
| `Csv.Columns` | CSV の順序で `Name`、`Type`（`String` または `Integer`）、`Required` を指定。 `String` は `MaxLength` と `Validation: "AsciiAlphanumeric"`、`Integer` は `Min`／`Max` を省略可能 |
| `Csv.RowOrder` | `FileOrder` はファイル順。 `ContiguousSequence` は `Column` の必須 Integer 列で並べ替え、1から取り込み件数までの連番を検証 |
| `Mapping` | 必須の String 列を `SourceColumn`、配列IDを `TargetArray` に指定。 `Conversion: "Identity"` で値をそのまま使い、`Placement: "Sequential"` で0番から順番に格納 |
| `OpcUa.Arrays` | 1次元の `DataType: "String"` 配列を1つ定義。 `Id`、`NodeId`、`Length`、`ElementMaxLength` を指定。要素数は `MaxRows` 以上かつ最大1,000 |
| `OpcUa` | `CountNodeId`（UInt16）、`RequestNodeId`（Boolean）、`CompleteNodeId`（Boolean）、`StatusNodeId`（UInt16）。 `TimeoutSeconds` は既定60秒、`PollIntervalMilliseconds` は既定250ms |

マッピングに含まれない列も、CSV の検証とプレビューに含まれます。例えば、サンプルの `No` は並べ替えに使い、PLC には `Value` だけを送ります。転送する値が配列の `ElementMaxLength` を超える場合は取り込み時にエラーになります。数値配列、複数の配列への振り分け、構造体配列、値の変換は将来の拡張候補です。

### NodeId と既存設定

PLC を構造体化した場合も、[BrowseVariables](../BrowseVariables/README.md) で公開された**メンバーの NodeId** を確認し、配列とハンドシェイクの各キーに転記します。名前空間 URI 付きの NodeId を使用できます。構造体メンバーの変数名やパスはアプリ側で組み立てません。

`Masters` がない既存設定は、直下の `ValuesNodeId`、`CountNodeId`、`RequestNodeId`、`CompleteNodeId`、`StatusNodeId` と既存のタイムアウト・ポーリング設定を持つ単一のサンプルとして読み込まれます。複数マスタへ移行するときは設定のバックアップを取り、設定例の `Masters` を追加し、現在の NodeId と時間設定を最初の定義の `OpcUa` に転記してから次の定義を追加してください。 `PreviewRowLimit` の場所は同じです。 `Masters` がある場合は新形式が使用され、空配列の場合は選択できるマスタがなくなります。無効なマスタ定義は起動ログで確認してください。

#### 旧形式のまま構造体へ移行する場合

`Plugins:MasterImport` の直下に `ValuesNodeId` などがあり、`Masters` がない場合は、設定ファイルを控えたうえで次の5項目の値を差し替えます。サンプル PLC と異なる場合は BrowseVariables で取得した NodeId を指定します。

~~~json
{
  "ValuesNodeId": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stMasterImport.asValues",
  "CountNodeId": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stMasterImport.uCount",
  "RequestNodeId": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stMasterImport.bUpdateRequest",
  "CompleteNodeId": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaSend.stMasterImport.bUpdateComplete",
  "StatusNodeId": "nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaSend.stMasterImport.uUpdateStatus"
}
~~~

`PreviewRowLimit`、`TimeoutSeconds`、`PollIntervalMilliseconds`、`Connection` などの使用中の値は保持します。編集するファイルは起動ログの `Application settings` で確認します。既定では Windows サービスが `%ProgramData%\mono-tec\MonoMaintOpcUa\config\appsettings.json`、Visual Studio からの起動が `%LOCALAPPDATA%\mono-tec\MonoMaintOpcUa\config\appsettings.json` を使用します。保存後にサービスまたは開発用 Host を再起動します。

### サンプルの PLC 構造体メンバー

サンプルの NodeId は名前空間 URI `urn:KEYENCE:PLC:OpcUaServer` を使います。次のキーは選択したマスタの `OpcUa` 以下を指します。

| PLC 変数 | PLC データ型 | OPC UA | 設定のキー |
|---|---|---|---|
| stOpcUaReceive.stMasterImport.asValues | ARRAY[0..999] OF STRING[5] | String、1次元、1,000要素、入出力 | Arrays[0].NodeId |
| stOpcUaReceive.stMasterImport.uCount | UINT | UInt16、入出力 | CountNodeId |
| stOpcUaReceive.stMasterImport.bUpdateRequest | BOOL | Boolean、入出力 | RequestNodeId |
| stOpcUaSend.stMasterImport.bUpdateComplete | BOOL | Boolean、PLC からの出力 | CompleteNodeId |
| stOpcUaSend.stMasterImport.uUpdateStatus | UINT | UInt16、PLC からの出力 | StatusNodeId |
| stMasterCurrent.asValues | ARRAY[0..999] OF STRING[5] | 非公開 | — |
| stMasterCurrent.uCount | UINT | 非公開 | — |

確定済み構造体の更新は PLC 内部で行います。アプリは公開された受信メンバーに書き込み、PLC から完了と状態を読み取ります。

通信開始時、更新要求と更新完了が両方 OFF であることを確認します。配列の DataType、ValueRank、ArrayDimensions を確認し、件数ノードが UInt16 として読み取れることを確認します。受信配列には取り込んだ全件を書き込み、定義された配列長まで未使用部分を空文字で埋めます。例えば、サンプルで1,000件の取込後に7件を送ると、8件目以降も空文字で上書きします。配列と件数の書き込みが両方 Good で、件数の読み戻しが一致し、PLC が待機状態である場合に限り更新要求を ON にします。配列の読み戻しは行いません。PLC 側は受信データを検証し、正常時のみ確定済み領域を更新します。PLC の更新完了が ON になったときにステータスを読み、要求を OFF にし、完了が OFF に戻るまで待ちます。ステータス2と正常な切断を確認して成功とします。

| 更新状態 | 意味 |
|---:|---|
| 0 | 待機中 |
| 1 | 更新中 |
| 2 | 更新完了 |
| 3 | 更新異常 |

PLC 側では、要求が ON の間は確定結果と更新完了を保持し、要求が OFF になったときに更新完了を解除してください。タイムアウトや通信断の際は自動再送を行いません。更新要求を送信した後に応答が失われた場合は、要求・完了・更新状態と確定済みマスタを PLC 側で確認し、PLC の手順で待機状態に復帰させてから再実行します。要求と完了のいずれかが ON の間は、次の転送はデータ書き込み前に停止します。同一 Host 内では同時転送を拒否します。同じ PLC へ送信する Host は1つにしてください。

アプリと SDK で1,000要素の String 配列を準備できることをローカルで確認しています。サーバーの MaxArrayLength、1回の Write で許可されるノード数（このアプリは2）、配列メタデータ、メッセージの実効上限は接続先で確認してください。必要な属性が取得できない場合も書き込み前に停止します。PLC の受理、PLC 側の反映、1,000件書き込みの所要時間は結合試験で確認します。[Variable NodeClass と配列属性](https://reference.opcfoundation.org/specs/OPC-10000-3/5.6.2) [Server の OperationLimits](https://reference.opcfoundation.org/specs/OPC-10000-5/6)

### 件数ノードを確認する

件数が `BadNodeIdUnknown` の場合、まず Host の `Application settings` ログに出力された実行用設定を開き、選んだマスタの `OpcUa.CountNodeId`（旧形式では `Plugins:MasterImport:CountNodeId`）を確認します。標準サンプルは `nsu=urn:KEYENCE:PLC:OpcUaServer;s=stOpcUaReceive.stMasterImport.uCount` です。既存の実行用設定はサンプルを更新しても自動では上書きされません。

KV-STUDIO 側では、現在シミュレータで実行しているプロジェクトの受信構造体にある `uCount` を OPC UA に読み書き可で公開し、設定をシミュレータに反映します。[BrowseVariables](../BrowseVariables/README.md) で同じ接続先の公開変数を参照し、表示された名前空間 URI 付き NodeId を転記します。Browse 名と NodeId の文字列部分は一致しない場合があります。データ型はスカラーの UInt16 です。シミュレータに件数ノードが見つからない場合は、公開設定と反映先を確認してください。設定変更後は Host を再起動します。

## OPC UA 接続設定

管理者権限で `C:\ProgramData\mono-tec\MonoMaintOpcUa\config\appsettings.json` を開き、`Connection` を確認します。Windows サービスの PKI は `C:\ProgramData\mono-tec\MonoMaintOpcUa\pki` です。Visual Studio から起動する場合は、設定と PKI が `%LOCALAPPDATA%\mono-tec\MonoMaintOpcUa` 配下にあります。

| `Connection` のキー | 同一 PC のシミュレータ | KV-8000 実機向けの例 |
|---|---|---|
| `EndpointUrl` | `opc.tcp://localhost:4840` | `opc.tcp://<PLC_IP>:4840` |
| `TimeoutSeconds` | `15` | `15` |
| `SecurityMode` | `None` | `SignAndEncrypt` |
| `SecurityPolicy` | `None` | `Basic256Sha256` |
| `AuthenticationMode` | `Anonymous` | `UserName` |
| `UserName` | 省略 | `<PLC_USERNAME>` |
| `Password` | 省略 | `<PLC_PASSWORD>` |
| `AllowUnencryptedLoopback` | `true` | `false` |

実機欄は PcStatusMonitor と MonoMaint OPC UA で接続を確認した組み合わせです。IP アドレスと認証情報は導入先に合わせて置き換えてください。検証用アカウントは検証環境に限ります。暗号化なし・匿名認証は隔離された同一 PC 上のシミュレータで使います。設定と一致するエンドポイントに接続し、暗号化なしへの自動切替は行いません。`None` でも SDK がローカルの証明書ストアを準備する場合があります。 [PcStatusMonitor の設定 JSON と接続エラーの対処](../PcStatusMonitor/README.md#opc-ua-の接続設定)

### KV-8000 実機への初回接続

1. PLC に暗号化とユーザー認証を設定します。Installer のウィザードでは接続先を指定し、ユーザー名・パスワードは上記の `appsettings.json` に設定します。管理者 PowerShell で `Restart-Service -Name MonoMaintOpcUa` を実行し、起動ログの `Application settings` で設定パスを確認します。 [KV-8000 実機の設定](../../plc/Keyence/KV8000/README.md#kv-8000-実機の設定)
2. 検証用マスタで PLC 転送を実行し、`monomaint-YYYYMMDD.log` を確認します。初回接続では、PLC の証明書が信頼ストアに登録されていないと、次のエラーが出る場合があります。

   ~~~text
   BadCertificateUntrusted (0x801A0000)
   Could not verify security on OpenSecureChannel response.
   ~~~

3. [サーバー証明書の登録手順](#サーバー証明書を1件だけ登録する) に従って対象 PLC の公開証明書を追加します。PLC がクライアント証明書の手動登録を求める場合は、Blazor の `pki\certs` にある該当する公開 `.der` を PLC に登録します。
4. 管理者 PowerShell でサービスを再起動し、検証用 CSV を再転送します。転送完了、PLC の更新状態、HMI の件数を確認します。 [結合検証チェックリスト](#結合検証チェックリスト)

### サーバー証明書を1件だけ登録する

Windows サービスの PKI は `C:\ProgramData\mono-tec\MonoMaintOpcUa\pki` です。共通ライブラリは未信頼の証明書を自動で受け入れず、この PKI の下に拒否ストアと信頼済みピアストアを持ちます。

| PKI の下のフォルダ | 用途 |
|---|---|
| `rejected\certs` | 接続時に拒否された PLC の公開証明書を確認する場所 |
| `trusted\certs` | 照合して承認した PLC の公開証明書を追加する場所 |
| `certs` | PLC 側の信頼登録に使用する Blazor の公開証明書 |
| `private` | Blazor の秘密鍵。アクセスを制限して保管 |

管理者 PowerShell で拒否された公開証明書を一覧表示します。日時を初回接続のログと突き合わせ、PLC 管理者など信頼できる別経路で確認した拇印と照合します。証明書の有効期限も確認してください。 [証明書の内容を確認する方法](https://learn.microsoft.com/ja-jp/windows-server/administration/windows-commands/certutil#-dump)

~~~powershell
$pki = Join-Path $env:ProgramData 'mono-tec\MonoMaintOpcUa\pki'
$rejected = Join-Path $pki 'rejected\certs'
Get-ChildItem -LiteralPath $rejected -File -Filter '*.der' |
    Select-Object Name, LastWriteTime
~~~

対象 PLC の証明書だと確認できたら、次の例のファイル名をその1件の名前に置き換えて実行します。`trusted\certs` がすでにある場合は、そのフォルダに追加します。コピー先に同名ファイルがある場合はコマンドが停止します。既存ファイルの拇印を照合し、同じ証明書なら追加は不要です。 [上書きを拒否する .NET のファイルコピー](https://learn.microsoft.com/ja-jp/dotnet/api/system.io.file.copy)

~~~powershell
$fileName = 'verified-plc-server.der'
$trusted = Join-Path $pki 'trusted\certs'
[IO.Directory]::CreateDirectory($trusted) | Out-Null
[IO.File]::Copy((Join-Path $rejected $fileName), (Join-Path $trusted $fileName))
~~~

`rejected` には他の接続先の証明書も残るため、登録対象は照合済みのファイルだけです。PcStatusMonitor の PKI は `C:\ProgramData\mono-tec\PcStatusMonitor\pki` にあり、同じ PLC でも両アプリでそれぞれ信頼登録します。 [証明書のバックアップ・復元](../../plc/Keyence/KV8000/README.md#pki-のバックアップと復元) · [証明書の保守運用](../../plc/Keyence/KV8000/README.md#証明書の保守運用)

## インストール後の運用

### Network options

Web 待受アドレスはブラウザが接続するこの PC のアドレスです。OPC UA 接続先はこの PC から接続する PLC またはシミュレータのアドレスです。2つの設定は独立しています。例えば、Web 待受が `localhost` でも、ネットワーク上の実機 PLC に接続できます。

| 設定項目 | 選択可能となる条件 | 設定内容 |
|---|---|---|
| Allow unencrypted OPC UA to the local simulator | OPC UA 接続先がループバック（例 `localhost`、`127.0.0.1`、`[::1]`） | ローカルシミュレータへの非暗号化・匿名 OPC UA 接続を許可 |
| Add a Windows Firewall rule for the web TCP port | Web 待受に具体的な LAN IPv4 アドレスを入力した場合 | 指定した待受アドレス・TCP ポートへの受信ルールを追加 |
| Allow unauthenticated HTTP access from the LAN | Web 待受に具体的な LAN IPv4 アドレスを入力した場合 | LAN から Web 画面への未認証 HTTP アクセスを許可。Installer で LAN 待受を選んだ場合はチェックが必要 |

すべて既定では未チェックです。LAN に公開するには、実際にこの PC に割り当てられた IPv4 アドレスを入力してください。Web 待受が `localhost` やループバックの場合は、Firewall と LAN HTTP の項目が無効になります。OPC UA 接続先が非ループバックの場合は、非暗号化 OPC UA の項目が無効になります。Back で待受アドレスや OPC UA 接続先を変更すると、それぞれに対応する項目のチェックが解除されます。

| 利用パターン | Web 待受アドレス | OPC UA 接続先の例 | 選ぶ項目 |
|---|---|---|---|
| 同じ PC のローカルシミュレータ | `localhost` | `opc.tcp://localhost:4840` | 暗号化なしでシミュレータに接続する場合は **Allow unencrypted OPC UA to the local simulator** |
| 実機 PLC・Web は同じ PC だけで利用 | `localhost` | `opc.tcp://192.168.1.50:4840` | なし。OPC UA の暗号化を維持 |
| 実機 PLC・Web は LAN 内の別端末から利用 | `192.168.1.20`（アプリをインストールする PC の IP） | `opc.tcp://192.168.1.50:4840` | **Allow unauthenticated HTTP access from the LAN**。Installer で受信ルールを作る場合は **Add a Windows Firewall rule for the web TCP port** も選択 |

非暗号化 OPC UA を選ばない場合、新規設定は `SignAndEncrypt / Basic256Sha256 / Anonymous` です。実機でユーザー認証を使う場合は、[OPC UA 接続設定](#opc-ua-接続設定)に従って `appsettings.json` を変更してください。

未認証 HTTP では利用者の認証も Web 通信の暗号化も行われません。画面で取り込んだ CSV は平文で通信し、画面にアクセスできる端末からは PLC への転送を操作できます。信頼できるネットワーク内で使い、インターネットには公開しないでください。接続元の制限や HTTPS が必要な場合は、[LAN 内へ公開する場合](#lan-内へ公開する場合)の設定を確認してください。

Installer の AppId は `mono-tec.MonoMaintOpcUa` です。セットアップでは Windows サービスが実行中であることと、Host が起動を通知したことを確認します。

上書きインストールでは、既存サービスの停止を待って本体を更新し、設定ファイル・ログ・証明書を保持して再起動します。既存の設定がある場合は、Web 待受アドレス・現在の Web ポート・OPC UA 接続先・ログ保持日数を表示します。`web-port.json` がある場合は、そのポートを優先して表示します。ポート以外は参照専用で、表示されたポートのまま進むと設定ファイルはそのままです。別の番号を入力した場合だけ `web-port.json` に反映します。設定を読み込めない場合は理由を表示し、既存ファイルを保持します。Installer が管理するファイアウォールルールがある場合は、同じポートに更新します。それ以外の設定は `appsettings.json` と既存のルールを引き続き使用します。アンインストールはサービスを停止して登録とアプリを削除し、Installer が登録したファイアウォールルールを解除します。ProgramData の設定・ログ・証明書は再導入に備えて保持します。

| 用途 | 場所 |
|---|---|
| アプリ既定配置 | C:\Program Files\mono-tec\MonoMaintOpcUa |
| 本番設定 | C:\ProgramData\mono-tec\MonoMaintOpcUa\config\appsettings.json |
| 以前の Installer によるポート上書き（存在する場合） | C:\ProgramData\mono-tec\MonoMaintOpcUa\config\web-port.json |
| Serilog | C:\ProgramData\mono-tec\MonoMaintOpcUa\logs\monomaint-YYYYMMDD.log |
| OPC UA 証明書 | C:\ProgramData\mono-tec\MonoMaintOpcUa\pki |

Installer は SYSTEM と Administrators の管理権限を確保し、LocalService にアプリの実行とデータへのアクセスに必要な権限を設定します。アプリ本体の配置先は既定の Program Files 配下です。ログは日単位でローテーションし、既定で30日間保持します。サービスモードは固定の ProgramData を使い、Visual Studio の開発実行は開発用のパスを使います。[ASP.NET Core の Windows サービス ホスティング](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/windows-service?view=aspnetcore-10.0)

### サービスと Web ポート

管理者 PowerShell または services.msc から操作します。

~~~powershell
Get-Service MonoMaintOpcUa
Stop-Service MonoMaintOpcUa
Start-Service MonoMaintOpcUa
Restart-Service MonoMaintOpcUa
~~~

サービスを停止してから設定を編集します。web-port.json がある場合はその Port が appsettings.json の Web.Port に優先します。設定を保存してサービスを起動し、ブラウザで新しい URL を確認します。起動しない場合は、ポート競合、設定 JSON、ProgramData のログ、Windows イベント ログを確認してください。

### サービス開始エラー 1053 の切り分け

エラー 1053 は、サービスが Windows の開始要求に応答できなかったことを示します。エラー番号だけでは、実行パス、権限、設定、ポートのどこで失敗したかは特定できません。Setup が失敗した場合は、設定や証明書を保ったままログを確認し、原因を修正してから同じ Installer を再実行してください。サービス開始後のセットアップに失敗した場合の終了コードは `20` です。

Windows ではサービス判定の前に 100ms 待機する暫定対策を入れています。Windows 上の Visual Studio からの起動にもこの待機が入ります。根本原因と暫定対策の削除条件は継続調査中です。[Issue #17](https://github.com/mono-tec/mono-lib-opcua-client/issues/17)

Application ログのソース `MonoMaintOpcUa` で、イベント ID 1000 はセッション 0 でのコンソール起動判定、1001 はサービス判定中の例外、1002 はサービスモードでの初期化開始、1003 はサービスホストまたはサービス制御処理の例外を示します。`Service control manager connected. Starting the web host.` が記録されていれば、サービス制御マネージャーとの接続後に Web ホストの初期化まで進んでいます。

1. 管理者 PowerShell でサービスが停止していることを確認し、発行済み EXE を単体で実行します。以下は既定のインストール先の例です。画面を確認後、Ctrl+C で終了してからサービスを開始します。

   ~~~powershell
   $app = Join-Path $env:ProgramFiles 'mono-tec\MonoMaintOpcUa\MonoMaintOpcUa.exe'
   $data = Join-Path $env:ProgramData 'mono-tec\MonoMaintOpcUa'
   Push-Location "$env:windir\System32"
   try { & $app --data-dir $data } finally { Pop-Location }
   ~~~

2. `sc.exe qc MonoMaintOpcUa` とレジストリの `ImagePath` を照合します。登録内容は、引用符で囲んだ実行ファイルの絶対パスだけです。LocalService で起動したアプリは、既定の `%ProgramData%\mono-tec\MonoMaintOpcUa` から設定を読み込みます。通常のサービス起動に `--data-dir` は不要です。実行アカウントは `NT AUTHORITY\LocalService` です。Installer が途中まで処理した場合は既存サービスを利用してください。サービスが未登録で、EXE・設定・アクセス権を準備済みの検証端末で登録だけを試す場合は、管理者のコマンドプロンプトから実行できます。

   ~~~bat
   sc.exe create MonoMaintOpcUa binPath= "\"C:\Program Files\mono-tec\MonoMaintOpcUa\MonoMaintOpcUa.exe\"" start= delayed-auto obj= "NT AUTHORITY\LocalService"
   sc.exe qc MonoMaintOpcUa
   ~~~

   ~~~powershell
   Get-ItemProperty 'HKLM:\SYSTEM\CurrentControlSet\Services\MonoMaintOpcUa' |
       Select-Object ImagePath, ObjectName
   ~~~

3. `sc.exe start MonoMaintOpcUa`、続いて `sc.exe queryex MonoMaintOpcUa` を実行します。Setup のログには登録結果、`sc.exe qc` と `queryex` の結果、データフォルダと設定ファイルの ACL が記録されます。LocalService はアプリ本体と設定を読み取り、`logs` と `pki` に書き込みます。
4. イベント ビューアーの「Windows ログ → システム」で `Service Control Manager`、必要に応じて「アプリケーション」で `.NET Runtime` を確認します。Windows のサービス制御を先に受け付けてから Web ホストを初期化します。Setup はサービスの状態と Web の起動完了を別々に確認します。Application ログのソース `MonoMaintOpcUa` と、ProgramData の `logs\monomaint-YYYYMMDD.log` で起動段階を確認できます。ファイルが作られない場合は、`ImagePath`、実行ファイルの存在、LocalService のアクセス権を Setup・Windows のログと突き合わせます。
5. サービスが実行中になったら設定した URL で Web 画面を確認します。修正後の Installer で、設定を保持した再インストールとサービスの再起動を確認します。

### LocalService の保存先とアクセス権

インストールを実行したアカウントは、通常のエクスプローラーからアプリ専用フォルダの一覧とログを確認できます。別アカウントの管理者資格情報で Setup を実行した場合は、その管理者アカウントに権限が付きます。設定ファイルと証明書の内容は管理者権限で開いてください。ACL を確認する場合は、管理者 PowerShell で次を実行します。

~~~powershell
$principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
$principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

$root = Join-Path $env:ProgramData 'mono-tec\MonoMaintOpcUa'
icacls.exe (Split-Path -Parent $root)
foreach ($path in @($root, "$root\config", "$root\logs", "$root\pki")) {
    icacls.exe $path
}
~~~

Installer はアプリ専用フォルダの ACL を再インストールでも再適用します。まず以下の権限を明示的に付与し、その後で親から継承した権限を除きます。共有の `%ProgramData%\mono-tec` は状態のみ確認し、ACL は変更しません。

| 対象 | Administrators／SYSTEM | LocalService | インストールを実行したアカウント |
|---|---|---|---|
| `MonoMaintOpcUa` データルート | フルコントロール | 読み取り・実行 | フォルダの一覧・移動 |
| `config` | フルコントロール | 読み取り・実行 | フォルダの一覧・移動 |
| `logs` | フルコントロール | 変更 | フォルダの一覧・ログの読み取り |
| `pki` | フルコントロール | 変更 | フォルダの一覧・移動 |

`config`、`logs`、`pki` の権限は、通常の継承が有効な子フォルダ・ファイルにも適用されます。個別に継承を無効化したファイルや明示的な拒否がある場合は、その項目の ACL を確認してください。データや秘密鍵の ACL を一括で初期化する処理は行いません。管理者の PowerShell でもアクセスが拒否される場合は、対象フォルダの所有者と明示的な拒否を確認し、管理者がアクセスを復旧してから Setup を再実行してください。共有親フォルダ全体の ACL 緩和は不要です。[icacls の権限・継承の仕様](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/icacls)

起動時のファイルログは `--data-dir` で指定したルートの `logs\monomaint-YYYYMMDD.log` です。サービス登録の既定値は `C:\ProgramData\mono-tec\MonoMaintOpcUa\logs\monomaint-YYYYMMDD.log` になります。ログフォルダ自体を開けない場合はアプリのファイルに記録できないため、Setup ログの `icacls.exe` の引数と終了コード、およびコンソールに出力されるエラーコードとログパスを照合してください。

### LAN 内へ公開する場合

Installer の [Network options](#network-options) で LAN HTTP を選択した場合、別端末から指定した Web 待受アドレス・ポートでアクセスします。例えば待受が `192.168.1.20`、ポートが `8080` の場合は `http://192.168.1.20:8080/` を開きます。HTTP 公開に証明書は不要です。

**Add a Windows Firewall rule for the web TCP port** も選択すると、Installer が指定した待受アドレス・ポート宛ての TCP 受信ルール `mono-tec.MonoMaintOpcUa.Web` を登録します。接続元アドレスとネットワークプロファイルはともに Any です。既定の localhost 設定ではルールを追加しません。必要な接続元やプロファイルの制限は、導入先の Windows ファイアウォールで調整してください。

既存導入の公開先を変更する場合は、サービスを停止して `appsettings.json` の `Web.Address`、`Web.Port`、`Web.AllowInsecureLan` を変更します。例は次のとおりです。

~~~json
"Web": {
  "Address": "192.168.1.20",
  "Port": 8080,
  "AllowInsecureLan": true
}
~~~

Installer 管理のルールがある場合は、待受ポートやアドレスの変更に合わせて管理者 PowerShell または「セキュリティが強化された Windows Defender ファイアウォール」で更新します。

~~~powershell
$rule = Get-NetFirewallRule -Name 'mono-tec.MonoMaintOpcUa.Web'
$rule | Get-NetFirewallPortFilter | Set-NetFirewallPortFilter -LocalPort 8080
$rule | Get-NetFirewallAddressFilter | Set-NetFirewallAddressFilter -LocalAddress 192.168.1.20
~~~

HTTPS に切り替える場合は `AllowInsecureLan` を `false` にし、`PublicHost` を証明書の名前に、`CertificatePath` を PFX ファイルに設定します。必要なら `CertificatePassword` をローカル設定に指定し、LocalService に証明書ファイルの読み取りを許可します。従来どおり `AllowedWindowsGroup` を設定した場合は、指定グループで Windows 認証を使用します。Web の待受設定と OPC UA の暗号化・認証は独立しています。

## ログの設定

Windows サービスのログは既定の `%ProgramData%\mono-tec\MonoMaintOpcUa\logs` に出力されます。Visual Studio での起動時はユーザーのデータフォルダの `logs` を使います。運用データのルートを変更する独自サービス構成では、サービスの起動引数 `--data-dir` に絶対パスを指定し、実行アカウントの権限も設定します。この指定は設定・ログ・PKI に共通です。

~~~json
"OperationalLogging": {
  "RetentionDays": 30,
  "MinimumLevel": "Information",
  "OpcUaSdkLevel": "Warning"
}
~~~

`RetentionDays` は1～365日です。日単位でローテーションし、ログファイルを開くタイミングで保持期間を超過した世代を削除します。アプリと OPC UA SDK のログレベルは個別に変更でき、`Verbose`、`Debug`、`Information`、`Warning`、`Error`、`Fatal` を指定できます。変更後にサービスを再起動してください。起動・終了、CSV の件数と検証結果、PLC 接続、転送・ハンドシェイクの結果を記録します。アプリの運用ログには CSV の内容や認証情報を記録しません。[Serilog のファイル保持設定](https://github.com/serilog/serilog-sinks-file) [OPC UA SDK のログとデータ分類](https://github.com/OPCFoundation/UA-.NETStandard/blob/master/docs/Diagnostics.md)

## トラブルシューティング

| 現象 | 確認箇所 |
|---|---|
| ブラウザからアクセスできない | サービスの実行状態、`Web.Address`、`Web.Port`、ポート競合。既存導入では `web-port.json` の優先設定、LAN ではファイアウォールも確認 |
| OPC UA に接続できない | PLC・シミュレータの稼働状態、`Connection.EndpointUrl`、暗号化・認証・証明書の設定。共通のエラーメッセージは [PcStatusMonitor の対処表](../PcStatusMonitor/README.md#opc-ua-接続時のメッセージ) を参照 |
| CSV の取り込みに失敗する | 選択したマスタの `Csv` 定義とファイルの文字コード、ヘッダー、列数、入力値 |
| PLC への転送に失敗する | 選択中のマスタの NodeId、Browse の `UserAccessLevel`、ログの OPC UA StatusCode |
| マスタ更新が完了しない | PLC の更新要求・更新完了・更新状態と確定済みマスタ。再実行前に PLC が待機状態に戻っているか確認 |
| 設定変更が反映されない | 起動ログの `Application settings` に出る設定パス、サービスの再起動、ポート変更時は `web-port.json` |

アプリの動作や通信結果は、管理者 PowerShell で最新のログを開いて確認できます。

~~~powershell
$log = Get-ChildItem "$env:ProgramData\mono-tec\MonoMaintOpcUa\logs" -Filter 'monomaint-*.log' |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1
if ($log) { Get-Content -LiteralPath $log.FullName -Tail 100 }
~~~

起動時のファイルログがない場合は、イベント ビューアーの「Windows ログ → アプリケーション」で `MonoMaintOpcUa` を確認します。サービス開始の切り分けは [サービス開始エラー 1053](#サービス開始エラー-1053-の切り分け) を参照してください。

### 設定 JSON の文字化けでサービスが停止する場合

旧 Installer では新規設定を生成する際、UTF-8 のテンプレートを `LoadStringFromFile` で `AnsiString` に読み、`String` に変換して置換し、`SaveStringToFile` で ANSI に戻していました。環境のコードページを経由すると、日本語の `DisplayName` や `Description` と閉じる引用符が壊れ、起動ログに `loading the application settings` と `JsonReaderException` が記録される場合がありました。この症状ではサービスの開始要求後に設定の読み込みで停止します。[Issue #17 の開始要求タイムアウト 1053](https://github.com/mono-tec/mono-lib-opcua-client/issues/17) とは別の事象です。

修正版は `LoadStringsFromFile` と `SaveStringsToUTF8File` を使い、置換前後の文字コードを UTF-8 に揃えています。標準の表示名は `Sample Master`、説明は `Transfer values to the PLC in No order.` です。独自の表示名や説明には日本語も使えます。JSON の編集・保存時は UTF-8 を明示し、文字化けが発生したファイルは、保存形式を変えるだけで元の文字や引用符が戻らないため、該当箇所も修正します。

すでに壊れた設定は、修正版で更新インストールしても保持されます。[Step 6 の手順](#step-6-設定ファイルを確認する) でバックアップを取り、壊れた値と引用符を修正してからサービスを再起動してください。 [再現結果と検証項目](../../docs/verification/structured-release.md#installer-による-json-設定生成と-utf-8)

## 結合検証チェックリスト

リポジトリの `samples/MonoMaintOpcUa/samples/` に、[master-normal.csv](samples/master-normal.csv)（7件）と [master-1000.csv](samples/master-1000.csv)（1,000件）があります。検証する PLC と同じ接続先を [BrowseVariables](../BrowseVariables/README.md) で参照し、公開5メンバーの NodeId、型、配列次元、読み書き権限を確認します。更新要求と更新完了がともに OFF の状態で開始します。

| No. | 検証内容 | 期待結果 |
|---:|---|---|
| 1 | 7件の CSV を転送する | 件数7、更新状態2。HMI で確定済みの7件を確認できる |
| 2 | 1,000件の CSV を転送する | 件数1,000、更新状態2。確定済みデータの先頭と末尾を確認できる |
| 3 | 1,000件の直後に7件を転送する | 件数が7に縮小し、確定済み配列の8件目以降が消去される |
| 4 | 正常 CSV のコピーで `Value` を空欄にする | 取り込み時に入力エラーが表示され、PLC へ転送できない |
| 5 | 異なる転送先を持つ検証用マスタを追加し、対象を切り替える | 入力条件とプレビューが切り替わり、選択したマスタの転送先だけが更新される |
| 6 | PLC 側で有効件数と通知件数が一致しない条件を作る | 更新状態3。Blazor に更新失敗が表示され、確定済みマスタは保持される |
| 7 | インストーラを実行する | `MonoMaintOpcUa` が実行中になり、設定した URL で画面が開く |
| 8 | インストール版から7件を転送する | 本番設定の NodeId と接続設定で、HMI の確定済みマスタまで正常に更新される |

No. 6 では、PLC がカウントする `luMasterCount` と PC が通知した `stOpcUaReceive.stMasterImport.uCount` の NE 比較を PLC 側で確認します。PLC の結果が状態3でも、Blazor が更新要求を OFF にし、更新完了の OFF を待ってから失敗を表示することを確認します。

### KV-8000 実機で確認した結果

Windows サービスで起動し、`SignAndEncrypt / Basic256Sha256 / UserName` で接続できました。1,000件の CSV の読み込み、PLC への文字列配列転送、マスタ更新ハンドシェイクが正常に完了し、PLC の更新状態は `2` でした。HMI では `1000／1000件`、更新完了、先頭5件の値が正しいことを確認しました。 [実機検証記録](../../docs/verification/structured-release.md#2026-12-31-kv-8000-実機での-blazor-マスタ転送)

### 自動テストと運用試験

~~~powershell
dotnet build MonoTec.OpcUa.Client.slnx -c Release
dotnet run --project tests/MasterImportChecks -c Release --no-build
~~~

自動テストでは CSV の検証、マスタ別の転送先、7件・1,000件・件数縮小、書き込み失敗・件数の読み戻し不一致・PLC の状態3、タイムアウト、キャンセル、同時転送を確認します。結合検証チェックリストの残りの項目と、更新インストール・アンインストールは導入先で確認します。

PR #22 の標準設定を使い、Release ビルド、自動チェック5組、Windows x64 発行、インストーラ生成を確認しました。開発用ビルドと発行済み EXE を隔離した設定フォルダで起動し、構造体 NodeId を含む初期設定の生成、CSV マスタ取り込み画面の HTTP 応答、既存設定を使った再起動でファイルが保持されることを確認しました。
