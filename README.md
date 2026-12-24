# MonoTec.OpcUa.Client

FAシステムで PC から OPC UA サーバーへ接続するための .NET 10 共通ライブラリです。Phase 1 の初回構成では、接続確認に必要な処理を用意しています。

- `src/MonoTec.OpcUa.Client` に共通の接続設定と SDK 登録処理を収録。
- `samples/BasicConnection` はセッションを開き、Objects 直下を一覧表示し、指定ノードを読み取り、セッションを閉じます。
- [KV-8000／KV STUDIO の確認手順](plc/Keyence/KV8000/README.md)
- [SDK 選定と検証結果](docs/verification/phase1.md)

## ビルドと設定チェック

.NET 10 SDK と NuGet パッケージの取得に使うソースへのアクセスが必要です。

```powershell
dotnet restore
dotnet build --no-restore
dotnet run --project tests/ConnectionOptionsChecks
```

設定チェックは外部パッケージや PLC がなくても実行できます。

## 接続確認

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

この作業コピーには既存の `LICENSE` が提供されていません。OSS 公開時は元リポジトリの `LICENSE` を使用してください。
