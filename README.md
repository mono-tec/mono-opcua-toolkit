# MonoTec OPC UA Toolkit

Windows PC、PLC、HMI を組み合わせて時刻・設備状態・マスタデータを連携する、FA 向けの汎用リファレンス実装です。OPC UA の接続を試すサンプルから、定期タスクと Windows サービスとして配布できるアプリまでを収録しています。個別設備の業務ロジックや顧客固有の仕様は、利用先で実装する範囲です。

## 全体構成

PC Status Monitor はタスクスケジューラから起動し、Windows の時刻と監視状態を送ります。MonoMaint OPC UA はブラウザで受け付けた CSV を検証し、選択したマスタを転送します。両アプリが同じクライアントライブラリから PLC の構造体メンバーにアクセスし、PLC が確定した状態を HMI に表示します。PLC・HMI のプロジェクトは別リポジトリから取得できます。 [PLC・HMI サンプル](https://github.com/mono-tec/mono-sample-keyence-opcua)

検証用 PC では Windows、.NET 10 SDK、Visual Studio 2026 または VS Code を使用します。Installer 作成には Inno Setup 6、PLC・HMI 検証には KV STUDIO と VT STUDIO を使用します。Visual Studio からは [MonoTecOpcUaToolkit.slnx](MonoTecOpcUaToolkit.slnx) を開きます。この README は、ソリューション エクスプローラーの「ソリューション項目」からも開けます。

## サンプルを選ぶ

| 場所 | 内容 |
|---|---|
| `src/MonoTec.OpcUa.Client` | 接続設定、セッション、Browse、型付き Read／Write、証明書 |
| [BasicConnection](samples/BasicConnection) | 接続・読み取り・切断の最小サンプル |
| [BrowseVariables](samples/BrowseVariables/README.md) | PLC の構造体メンバー、属性、名前空間 URI 付き NodeId の取得 |
| [ReadWriteVariables](samples/ReadWriteVariables/README.md) | 構造体と従来のグローバル変数の読み書き検証 |
| [PC Status Monitor](samples/PcStatusMonitor/README.md) | Windows 時刻と PC 状態を送信する Run Once Host、Core、Plugins、タスク用 Installer |
| [MonoMaint OPC UA](samples/MonoMaintOpcUa/README.md) | 複数マスタ対応 Blazor Host、CSV Plugin、Windows サービス用 Installer |
| `tests/*Checks` | PLC なしで実行できる回帰テスト |

[構造体移行・配布の検証手順と既知の課題](docs/verification/structured-release.md) · [PLC・HMI サンプル](https://github.com/mono-tec/mono-sample-keyence-opcua) · [KV-8000／KV STUDIO の確認手順](plc/Keyence/KV8000/README.md)

## 検証環境と公開範囲

| 環境 | 確認した動作 |
| --- | --- |
| KV-X シミュレータと VT STUDIO | PC 時刻と状態の周期送信、Heartbeat 更新、通信タイムアウト後の HMI 表示 |
| KV-8000 実機 | 両アプリの暗号化・ユーザー認証接続。Blazor は Windows サービスから CSV 1,000件を転送し、PLC の更新状態 2 と HMI の件数・先頭5件を確認 |

実機での PC Status Monitor の確認記録は接続までです。マスタ転送の標準サンプルは最大1,000件の文字列配列を扱います。環境別の結果と残る検証項目は [PC 状態監視の記録](docs/verification/pc-status-monitor.md) と [構造体移行・配布の記録](docs/verification/structured-release.md) を参照してください。

Windows サービス起動エラー1053には、Windows で起動判定前に100 ms 待機する暫定対策を適用しています。根本原因の調査と、Installer の既存設定引き継ぎ・UTF-8 処理の共通化は継続課題です。 [初回リリースノート案と Issue 一覧](docs/initial-release.md)

## ビルドと設定チェック

.NET 10 SDK と NuGet パッケージの取得に使うソースへのアクセスが必要です。

```powershell
dotnet restore
dotnet build -c Debug --no-restore
dotnet build -c Release --no-restore
Get-ChildItem tests -Directory -Filter '*Checks' | ForEach-Object {
    dotnet run --project $_.FullName -c Release --no-build
    if ($LASTEXITCODE -ne 0) { throw "Check failed: $($_.Name)" }
}
```

パッケージの復元後は、回帰テストを PLC なしで実行できます。

## 共通ライブラリ API

`AddMonoTecOpcUaClient(connection, pkiRoot)` で登録した `OpcUaClient` を DI から取得します。`ConnectAsync` が返すセッションは呼び出し側が `await using` で破棄します。サーバーが返した切断ステータスを確認するには、破棄の前に `CloseAsync` を呼びます。SDK に非同期で破棄するサービスが含まれるため、ホストや DI コンテナーも非同期で破棄します。

```csharp
await using var session = await client.ConnectAsync(cancellationToken);
var children = await session.BrowseAsync("i=85", cancellationToken);
var result = await session.ReadAsync("i=2258", cancellationToken);
var closeStatus = await session.CloseAsync(cancellationToken);
```

Browse は指定ノードの直下を返します。Browse と Read では `ns=2;s=Example` のようなインデックス付き NodeId と、`nsu=urn:example;s=Example` のような名前空間 URI 付き NodeId を受け付けます。インデックスは接続先のセッションに依存するため、構成に永続化する場合は名前空間 URI を使用します。

Read は SDK 表現の値と項目の `OpcUaStatus`、取得できた場合はソースとサーバーのタイムスタンプを返します。値を使う前に `Status.IsGood` を確認してください。SDK がサービスエラーを返した場合は `OpcUaOperationException`、キャンセルや設定時間の超過は `OperationCanceledException` として扱います。セッション単位で要求と切断を直列化し、各呼び出しは待ち時間を含めて設定の `TimeoutSeconds` をキャンセル予算として使います。

`WriteAsync` は `OpcUaWriteRequest` で指定した `ushort`、`bool`、`ushort` と `string` の1次元配列を書き込みます。一括書き込みは要求順に項目ごとの結果を返します。各項目の `IsGood` を確認してから次の処理へ進んでください。書き込み先は管理者が指定した検証用公開変数を使用します。

`ReadManyAsync` は複数ノードの値を一括取得し、要求順に値・ステータス・タイムスタンプを返します。試験用の時刻配列・状態3ワード・Heartbeat の読み戻しに使えます。

## セキュリティとユーザー認証

`OpcUaConnectionOptions` の `SecurityMode`、`SecurityPolicy`、`AuthenticationMode`、`UserName`、`Password` で接続先の条件を指定します。`SecurityMode` の設定値は `None`、`Sign`、`SignAndEncrypt` です。`SecurityPolicy` には `None`、`Basic256Sha256`、`Aes128_Sha256_RsaOaep`、`Aes256_Sha256_RsaPss` の名称または標準ポリシー URI を指定できます。`AuthenticationMode` は `Anonymous` または `UserName` で、`UserName` は `SignAndEncrypt` を使います。

認証とセキュリティの項目を省略した既存設定では、`SignAndEncrypt / Basic256Sha256 / Anonymous` を使います。従来の `AllowUnencryptedLoopback: true` は同一 PC の匿名検証用として使えます。`AddMonoTecOpcUaClient` にエンドポイント診断用コールバックを渡すと、探索したエンドポイントの設定だけを記録できます。指定されたモード・ポリシー・認証方式に一致する場合に接続します。

運用サンプルでは、ローカルシミュレータと KV-8000 実機で接続設定を切り替えます。実機で確認した設定、初回の証明書登録、アプリごとの保存先は各 README を参照してください。 [PcStatusMonitor](samples/PcStatusMonitor/README.md#opc-ua-の接続設定) · [MonoMaint OPC UA](samples/MonoMaintOpcUa/README.md#opc-ua-接続設定)

## 接続確認

### Visual Studio で引数なしでデバッグ実行

1. `MonoTecOpcUaToolkit.slnx` を開き、`BasicConnection` をスタートアップ プロジェクトに設定します。
2. 同じ PC の承認済みシミュレータでは、同梱の `samples/BasicConnection/settings.json` を使います。
3. デバッグ プロファイルのコマンドライン引数を空欄にして F5 で起動します。ビルド時に `settings.json` が出力先にコピーされ、コンソールに読み込み先が表示されます。

同梱の `settings.json` は `localhost:4840`、タイムアウト120秒、Security Mode `None` を許可するローカル検証用です。ビルド時は、プロジェクトの `settings.json` が出力先に存在しない場合、またはプロジェクト側が新しい場合にコピーします。別環境の設定は Git 管理外の `settings.local.json` を作成し、デバッグ時の起動引数で指定してください。

### 設定ファイルを引数で指定

引数に設定ファイルを指定すると、そのファイルを優先します。相対パスは起動時の作業ディレクトリを基準に解決します。

```powershell
Copy-Item samples/BasicConnection/settings.example.json samples/BasicConnection/settings.local.json
dotnet run --project samples/BasicConnection -- samples/BasicConnection/settings.local.json
```

実行前に `settings.local.json` の `EndpointUrl` を対象サーバーの URL に変更します。既定値の `localhost:4840` は記入例です。出力された接続先、`Read` と `Close` のステータス、`$LASTEXITCODE` を確認します。

| 設定 | 内容 |
| --- | --- |
| `Connection.EndpointUrl` | `opc.tcp://ホスト:ポート`。サーバーが指定するパスがあれば追加 |
| `Connection.AllowUnencryptedLoopback` | 既定値 `false` で `SignAndEncrypt / Basic256Sha256` を指定。`true` は同一PCの隔離された試験用で、ループバックの Discovery URL と `None` を指定 |
| `Connection.TimeoutSeconds` | 接続・ブラウズ・読み取り・切断の共通タイムアウト。1〜300秒 |
| `ReadNodeId` | 読み取り対象の NodeId。`null` は標準の `ServerStatus.CurrentTime`。PLC のノードを指定する場合は対象セッションで確認した NodeId を使用 |

このサンプルは匿名ユーザーで接続します。暗号化接続では、通信相手の証明書の拇印を別経路で確認し、互いに信頼ストアに登録してください。クライアントの PKI は `%LOCALAPPDATA%\MonoTec\OpcUa\BasicConnection\pki` に保存します。相手に渡すのは公開証明書です。ローカル設定や秘密鍵は Git 管理外に置きます。

終了コードは、読み取りと切断がともに `Good` の場合は `0`、通信・タイムアウトなどの失敗は `1`、引数や設定のエラーは `2` です。

## ライセンス

[MIT License](LICENSE)
