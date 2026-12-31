# Phase 1／Phase 2 定期送信の検証記録

## 2026-12-24 ローカル検証

Windows x64、.NET SDK `10.0.400`、OPC Foundation UA .NET Client `2.0.4` を使用。NuGet のローカルキャッシュから復元した。

| 確認 | 結果 |
| --- | --- |
| `dotnet build --no-restore` | 5プロジェクト成功。警告0件、エラー0件 |
| `dotnet run --project tests/ConnectionOptionsChecks --no-build --no-restore` | 既存12件成功 |
| `dotnet run --project tests/PcStatusChecks --no-build --no-restore` | ビット範囲・重複・監視上限・必須設定、取得異常とタイムアウトの分離、ローカル時刻の配列化、OPC UA の `Boolean`・`UInt16`・`UInt16[]` の型、存在しない Windows サービスの判定、両方向の反転、部分失敗、Heartbeat 読み取り失敗・型不一致・書き込み拒否・応答不明が成功 |
| `dotnet publish samples/PcStatusMonitor -c Release -r win-x64 --self-contained false` | フレームワーク依存版の発行成功 |
| `dotnet publish samples/PcStatusMonitor -c Release -r win-x64 --self-contained true` | ローカルキャッシュに Windows x64 Runtime Pack がなく `NU1101`。公式フィードへ接続可能な環境で再検証が必要 |
| タスク・インストーラ | PowerShell の構文確認済み。スクリプトの `-WhatIf` 起動は PowerShell 実行ポリシーで拒否され、タスクトリガー生成の単体確認もアクセス拒否になった。タスク登録・解除、Inno Setup のコンパイルと導入は未実施 |
| OPC UA 実通信・PLC/HMI | 未実施。監視結果のビット集約および送信手順の確認は、実サーバーを使用しないテストで実施 |

## 指定検証サーバーでの再現手順

1. 管理者指定のエンドポイントと認証方式を確認し、対象リリースの情報を記録する。Discovery で公開サーバーを確認し、`BasicConnection` でセッション開始、Browse、標準ノードおよびダミー変数の Read、切断を確認する。
2. 5変数の名前空間 URI、NodeId、実際の `DataType`、`ValueRank`、読み書き権限を確認する。`auPcDateTime` は `UInt16` 配列8要素の期待順を PLC 側と照合する。試験用の `UInt16`、8要素配列、`Boolean` を書いて読み戻し、要求失敗と項目単位の失敗を区別する。
3. `PcStatusMonitor` を1回実行し、PLC で Windows ローカル時刻と3ワードの受信値を照合する。`bPcHeartbeat` の初期値を `false` と `true` にした両方で、1スキャンの受信完了パルスが出ることを確認する。
4. 指定した試験項目の書き込みを拒否できる条件で、残りの OPC UA 書き込みが部分的に成立しても Heartbeat と PLC 側の受信済み値が更新されないことを確認する。個別監視の取得異常が Error ビットとして配信される場合は、Heartbeat が更新されることも確認する。
5. 承認済みの検証端末で1分周期のタスクを動かし、ログ、タスク実行結果、PLC/HMI 表示を照合する。送信停止から180秒の無変化で通信異常になり、送信再開の次の反転で復旧すること、設定を保持した再導入、タスク解除を確認する。

技術ブログ用の結果には対象環境の版、ダミー NodeId、期待値、観測値、再現手順を残す。公開用の記録には実運用設定や認証情報を含めない。

## 2026-12-30 インストーラと運用機能の検証

| 確認 | 結果 |
| --- | --- |
| .NET 10.0.400 のソリューションビルド | 9プロジェクト成功。警告0件、エラー0件 |
| オフライン確認 | `ConnectionOptionsChecks`（12件）、`BrowseVariablesChecks`、`ReadWriteVariablesChecks`、`PcStatusChecks` が成功。日次ログと30日超の削除、OPC UA の項目別ステータス出力も確認 |
| Windows x64 発行と Inno Setup 6.7.4 | 公式 NuGet のランタイムで自己完結型発行に成功。`MonoTec.PcStatusMonitor.Setup.exe` のコンパイルに成功 |
| タスク定義 | Windows タスクスケジューラの `TASK_VALIDATE_ONLY` で XML を検証。実タスクが登録されていないことを確認 |
| 導入後の確認（#10） | 実インストール・アンインストール、Local Service での1分周期動作、外付け HDD の抜き差し、PC Status Monitor からの PLC/HMI 受信を対象端末で確認する |

管理者は `ReadWriteVariables` で KV-X500 と VT-STUDIO のシミュレータ間の表示まで確認済み。上表の PC Status Monitor の導入後の検証は別途実施する。

## 2026-12-30 タスク登録方式とログ設定ウィザード

`RegisterTask` 呼び出しでセットアップが停止した報告を受け、既存の Windows 管理サンプルと同様に UTF-16LE の XML を `schtasks /Create /XML` で取り込むよう変更した。`schtasks` の出力はセットアップログに残る。

ソリューションのビルド（警告・エラー0件）、オフライン確認4本、Windows x64 自己完結の発行、インストーラのコンパイルが成功。ウィザードの既定ログ先、カスタムの日本語パス、保持日数の範囲を検証用セットアップで確認した。Inno Setup が生成した UTF-16LE のタスク XML は Windows の `TASK_VALIDATE_ONLY` を通過した。対象端末での登録・起動・解除は確認待ち。

## 2026-12-31 KV-X シミュレータと VT-STUDIO での結合試験

| 確認 | 結果 |
| --- | --- |
| 初回導入と正常送信 | Host／Core／Plugins 構成の PcStatusMonitor をインストールし、タスクの1分周期実行で構造体メンバーへの OPC UA 送信を確認 |
| HMI 表示 | PC通信状態は「正常」。Windows 時刻、PostgreSQL の稼働、外付けストレージの接続を表示し、Status／Enable／Error は 3／3／0。正常送信後の Heartbeat 更新を確認 |
| 部分書き込み失敗 | DateTime の NodeId だけを無効化。DateTime は `BadNodeIdUnknown`、状態3項目は `Good`。PC 側は送信失敗として扱い、Heartbeat の更新処理に進まず切断 |
| 通信タイムアウト | 定期送信停止後に HMI が「異常」に変化し、監視状態は「不明」。PLC の確定済み状態3ワードは0になり、PC最終受信時刻は保持。HMI のタイムアウト設定表示は180秒 |

Heartbeat 両エッジの受信完了パルスの1スキャン単位の確認は省略。部分書き込み失敗時の PLC 側の確定済みデータと Heartbeat の保持、180秒の実測、送信再開後の復旧は未確認。 [Issue #10](https://github.com/mono-tec/mono-lib-opcua-client/issues/10)

## 2026-12-31 KV-8000 実機での接続確認

| 確認 | 結果 |
| --- | --- |
| 公開エンドポイント | 検証用 PLC の TCP ポート `4840` で `SignAndEncrypt / Basic256Sha256 / UserName` を検出 |
| 初回接続 | Discovery 後に `Delivery failed: A task was canceled.`。PcStatusMonitor の `pki\rejected\certs` に PLC のサーバー公開証明書が保存されていた |
| 信頼登録後 | 対象 PLC の証明書を確認し、PcStatusMonitor の `pki\trusted\certs` にコピーした後、暗号化とユーザー認証による接続に成功 |

この記録の実機確認範囲は PcStatusMonitor の接続まで。PcStatusMonitor の実機読み書きと Heartbeat／HMI 反映は別途確認する。Blazor のマスタ転送結果は [実機検証記録](structured-release.md#2026-12-31-kv-8000-実機での-blazor-マスタ転送) を参照。`None / None / UserName` は意図しない変数更新を抑止する目的で将来検討する。現行の接続検証では `UserName` に `SignAndEncrypt` が必要。 [実機設定と証明書の保守](../../plc/Keyence/KV8000/README.md#kv-8000-実機の設定) · [Issue #15](https://github.com/mono-tec/mono-lib-opcua-client/issues/15)
