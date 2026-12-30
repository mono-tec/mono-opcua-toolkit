# Phase 1 初回検証

検証日 2026-12-24。対象は Windows 上の .NET 10 コンソールと KV STUDIO シミュレータです。

## SDK 選定

`OPCFoundation.NetStandard.Opc.Ua.Client` 2.0.4 を採用しました。OPC Foundation が配布するクライアント用パッケージで、`net10.0` のアセットがあり、NuGet に MIT ライセンスが表示されています。クライアント専用パッケージにより、サーバーや PubSub を含むメタパッケージを追加せずに、Discovery、セッション、Browse、Read が利用できます。2.0.4 のリリースノートには、一部 PLC のエンドポイント判定に関する 2.0.3 からの接続互換性修正が記載されています。 [NuGet パッケージ](https://www.nuget.org/packages/OPCFoundation.NetStandard.Opc.Ua.Client/2.0.4) [公式リリースノート](https://github.com/OPCFoundation/UA-.NETStandard/releases/tag/2.0.4)

接続処理には公式 SDK の `ManagedSession` を使います。SDK の再接続機能は長時間運転を扱う際の出発点です。今回の短時間サンプルで通信断後の復旧は検証していません。 [公式セッションガイド](https://github.com/OPCFoundation/UA-.NETStandard/blob/master/docs/Sessions.md)

## 今回の実行結果

| 項目 | 結果 |
| --- | --- |
| OS | Windows 11 26H2、ビルド 26300.10253 |
| SDK | .NET 10.0.302 と 10.0.400 を確認。検証時の選択は 10.0.400 |
| Git | 2.55.0.windows.3。ワークスペースの `mono-lib-opcua-client` でローカル初期化 |
| ライセンス | 元の `LICENSE` は作業環境に未提供 |
| 設定チェック | `dotnet run --project tests/ConnectionOptionsChecks` で12件成功。IPv4／IPv6、パス、非ループバックの非暗号化指定、資格情報付き URL、ポート、タイムアウト等を確認 |
| 全体ビルド | `dotnet build --tl:off` が NuGet 復元で失敗。 `api.nuget.org:443` へのソケットアクセスが拒否され `NU1301` が発生。SDK を参照する C# コードのコンパイルとコンソール実行は未確認 |
| KV STUDIO / VT STUDIO | 標準のインストール情報とスタートメニューを調べたが、このセッションから製品と版を確認できなかった |
| ローカルポート | `netstat -ano -p TCP` の出力に TCP 4840 は見つからなかった。この時点でシミュレータの起動は確認できていない |
| OPC UA 接続 | Discovery、セッション開始、Browse、Read、切断、証明書の受け入れと拒否は未検証 |

## 接続成立後に確認する項目

- ダミーの単一変数と配列を公開し、NodeId、DataType、ValueRank、読み書き権限と結果の StatusCode を取得する。書き込みの可否や配列・構造体の表現は、公開資料からシミュレータでの対応を確認できていないため保留。
- 接続先停止と再起動を含む試験で、通信エラー、再接続、タイムアウトの挙動を採取する。
- シミュレータの版と設定を添えて [KV STUDIO 確認手順](../../plc/Keyence/KV8000/README.md) の実測結果を追記する。Phase 2 は基本通信が成立してから進める。

## KV-X500 公開グローバル変数の確認（2026-12-30 共有）

管理者が KV-X500 シミュレータで `BrowseVariables` を実行し、公開5変数の名前空間 URI 付き NodeId とデータ型を確認しました。ReadWriteVariables と PC Status Monitor の設定例に反映済みです。

| 変数 | 名前空間 URI 付き NodeId | 型 |
| --- | --- | --- |
| `auPcDateTime` | `nsu=urn:KEYENCE:PLC:OpcUaServer;s=auPcDateTime` | UInt16[] (8) |
| `uPcStatus` | `nsu=urn:KEYENCE:PLC:OpcUaServer;s=uPcStatus` | UInt16 |
| `uPcStatusEnable` | `nsu=urn:KEYENCE:PLC:OpcUaServer;s=uPcStatusEnable` | UInt16 |
| `uPcStatusError` | `nsu=urn:KEYENCE:PLC:OpcUaServer;s=uPcStatusError` | UInt16 |
| `bPcHeartbeat` | `nsu=urn:KEYENCE:PLC:OpcUaServer;s=bPcHeartbeat` | Boolean |

単一／一括 Write、読み戻し、Heartbeat による PLC 側受信確定は検証待ちです。PC Status Monitor の `DateTimeLayout` は添字順が確定するまで空欄です。 [PR #11](https://github.com/mono-tec/mono-lib-opcua-client/pull/11) · [Issue #1](https://github.com/mono-tec/mono-lib-opcua-client/issues/1) · [Issue #3](https://github.com/mono-tec/mono-lib-opcua-client/issues/3)
