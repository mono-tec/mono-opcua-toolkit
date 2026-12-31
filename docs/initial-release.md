# MonoTec OPC UA Toolkit 初回リリースノート案

## 収録内容

- .NET 10 向け OPC UA Client 共通ライブラリと、接続・Browse・Read／Write のサンプル。Browse で取得した名前空間 URI 付き NodeId を各アプリの設定に使用できます。
- PC Status Monitor の Host／Core／Plugins、1分周期の Run Once タスク、監視データの送信成功後に更新する Heartbeat。
- MonoMaint OPC UA の Blazor Host と CSV マスタ取り込み Plugin。JSON でマスタを選択し、入力を検証してプレビューした後、PLC と更新結果を照合します。
- Windows x64 向けの発行プロファイル、両アプリの Inno Setup Installer、PLC・HMI サンプルとの検証記録。

## 導入と検証

用途に合わせて [PC Status Monitor](../samples/PcStatusMonitor/README.md) または [MonoMaint OPC UA](../samples/MonoMaintOpcUa/README.md) の初回導入手順を使用してください。既存環境では ProgramData の設定と PKI を引き継ぎ、使用中の NodeId を確認します。

KV-8000 実機では両アプリの暗号化・ユーザー認証接続を確認しました。Blazor では1,000件のマスタ転送と HMI 表示を確認しています。 [検証範囲](verification/structured-release.md)

## 継続課題

| Issue | 確認・調査を継続する項目 |
| --- | --- |
| [#5](https://github.com/mono-tec/mono-lib-opcua-client/issues/5) | PC Status Monitor の JSON 設定と起動時検証 |
| [#6](https://github.com/mono-tec/mono-lib-opcua-client/issues/6) | ログ、終了コード、多重起動防止の運用検証 |
| [#15](https://github.com/mono-tec/mono-lib-opcua-client/issues/15) | PLC 公開インターフェースと機器別の検証記録 |
| [#17](https://github.com/mono-tec/mono-lib-opcua-client/issues/17) | サービス起動エラー1053。100 ms の暫定対策で運用し、根本原因は初回リリースの範囲外で調査 |
| [#26](https://github.com/mono-tec/mono-lib-opcua-client/issues/26)・[#27](https://github.com/mono-tec/mono-lib-opcua-client/issues/27) | リリース後の Backlog。Installer の既存設定引き継ぎと UTF-8 処理の共通化 |

ライセンスは [MIT](../LICENSE) です。
