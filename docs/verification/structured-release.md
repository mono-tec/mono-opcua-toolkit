# 構造体への移行と配布検証

## 確認済みの構成

- .NET 10 の Debug／Release ビルドは警告・エラーともに0。Release で5組の回帰テストが成功しました。
- Windows x64 の自己完結型で PC Status Monitor と MonoMaint OPC UA を発行し、既存の Inno Setup スクリプトから両方の Installer を生成しました。
- 発行済みの PC Status Monitor で停止フラグによるスキップと通信失敗時の終了を確認しました。発行済みの Blazor は構造体用の設定で起動し、CSV 取込画面の HTTP 応答を確認しました。
- BrowseVariables の実地確認では、KEYENCE の構造体メンバーの NodeId・型・アクセス権限を取得できたことが報告されています。
- 回帰テストでは、構造体を表す NodeId、読取専用ノードの保護、Heartbeat の順序、Plugin の DI 登録と Mutex、CSV の7件・1,000件・件数縮小、不正データと転送失敗・排他を検証します。
- KV-8000 実機では PcStatusMonitor と MonoMaint OPC UA の暗号化・ユーザー認証による接続を確認しました。Blazor は Windows サービスで動作し、1,000件の転送と HMI への反映まで確認済みです。 [PcStatusMonitor の接続記録](pc-status-monitor.md#2026-12-31-kv-8000-実機での接続確認) · [Blazor の実機検証](#2026-12-31-kv-8000-実機での-blazor-マスタ転送)

## 移行手順

1. タスクスケジューラの PC Status Monitor を無効にし、既存の Run Once が終了するのを待ちます。Blazor からの転送を止めます。運用設定と PLC・HMI プロジェクトの控えを取ります。
2. [BrowseVariables](../../samples/BrowseVariables/README.md) で `GlobalVars/stOpcUaReceive` と `GlobalVars/stOpcUaSend` 以下のメンバーを探します。画面またはパス付き JSON から `ExpandedNodeId` を転記し、配列の次元、型、接続ユーザーの Read／Write 可否も確認します。
3. [ReadWriteVariables](../../samples/ReadWriteVariables/README.md) を F5 で起動し、すべての対象ノードを読み取ります。次にローカルの試験設定を使い、PC 側の時刻・状態4項目の読み戻し後に Heartbeat が更新されることを確認します。マスタ配列は `Master` だけを設定した試験で、書き込み後に1,000要素を読み戻し、更新要求と件数が変わらないことを確認します。
4. [PC Status Monitor](../../samples/PcStatusMonitor/README.md) の `Nodes` と [Blazor](../../samples/MonoMaintOpcUa/README.md) の対象マスタの `OpcUa` に、確認済みの NodeId を反映します。既存インストールでは ProgramData の運用設定を手動で編集します。
5. PC Status Monitor を手動で1回実行し、ログと HMI の反映を照合します。問題がなければタスクを有効にします。同時起動がスキップされ、送信エラー時に Heartbeat が更新されないことを試験環境で確認します。
6. Blazor の Windows サービスを再起動し、7件、1,000件、件数を減らした CSV の順で転送します。更新要求・完了、件数の読み戻し、受信配列の末尾消去、PLC の確定結果と HMI 表示を確認します。
7. 安定動作を確認後に PLC 側の旧グローバル変数を整理します。KV-8000 では、シミュレータと別に暗号化・ユーザー認証を含めて再検証します。[PLC・HMI サンプル](https://github.com/mono-tec/mono-sample-keyence-opcua)

## 配布と運用

- Visual Studio のスタートアッププロジェクトと起動引数は各サンプル README を参照してください。Console は Host プロジェクトを発行してタスク用 Installer を作成し、Blazor は Windows サービス用 Installer を作成します。
- PC Status Monitor と Blazor の永続データは、それぞれ `%ProgramData%\mono-tec\PcStatusMonitor` と `%ProgramData%\mono-tec\MonoMaintOpcUa` にあります。設定・日別ログ・PKI の場所とサービスの操作手順は各 README に記載しています。
- 上書きインストールでは既存設定を保持します。構造体への移行は、ノードを確認した後に運用設定を編集する手順です。
- 同一 PC の隔離されたシミュレータと実機接続では [セキュリティ設定](../../README.md#セキュリティとユーザー認証) を使い分けます。認証情報、秘密鍵、実行ログは公開リポジトリに含めません。
- Windows サービス起動の 1053 には Windows 起動時の100ms待機を適用済みです。原因と暫定対策の削除条件は [Issue #17](https://github.com/mono-tec/mono-lib-opcua-client/issues/17) で管理しています。

## Installer による JSON 設定生成と UTF-8

### MonoMaint OPC UA で発生した起動異常

Windows サービスとして起動した直後、ProgramData の `appsettings.json` の読み込みで `InvalidDataException/JsonReaderException (0x80131500)` が発生した。Installer は開始コマンド成功後の監視でサービスの停止を検出した。原因は旧 `WriteInitialSettings` の `LoadStringFromFile`、`AnsiString` と `String` の暗黙のコードページ変換、`SaveStringToFile` の組み合わせ。日本語を含むマスタの説明付近で引用符が壊れ、発行済み EXE が設定読み込み段階で終了コード 1 を返すことを隔離環境で再現した。構造体対応の前後のテンプレート双方で再現した。Windows サービスが開始要求に応答できない [Issue #17](https://github.com/mono-tec/mono-lib-opcua-client/issues/17) の 1053 は別途調査する。

修正版は UTF-8 を読める `LoadStringsFromFile` と UTF-8 を書き込む `SaveStringsToUTF8File` を使用する。標準の表示名と説明は ASCII の英語に統一した。日本語の設定を扱う場合も、読み書きの両方で UTF-8 を明示する。ウィザード以外の設定更新ツールを用意する場合も、UTF-8 で JSON を解析・保存し、変更対象以外の設定が保持されることを確認する。

### 配布時の UTF-8 検証項目

| 検証 | 期待結果 | 確認結果 |
|---|---|---|
| 標準テンプレートと日本語を含むテンプレートから新規設定を生成し、待受ポート、接続先、ログ保持期間などを変更する | 生成したファイルを厳密な UTF-8 としてデコードし、JSON として解析できる。日本語、構造体 NodeId、ウィザードの指定値が保持される | Installer と同じ生成処理を使用する隔離テストで、ローカル用と LAN／暗号化用の両方を確認 |
| 生成した設定で発行済み EXE を起動する | `JsonReaderException` が出ず、CSV マスタ取り込み画面が表示される | 隔離環境で HTTP 200 を確認。Windows サービス登録と起動は導入先で確認 |
| 設定ファイルがある状態で新規設定の生成処理を呼ぶ | 既存の `appsettings.json` の内容が保持される | 隔離テストで確認。旧 Installer が壊した JSON は [手動で修復](../../samples/MonoMaintOpcUa/README.md#設定-json-の文字化けでサービスが停止する場合) |

PcStatusMonitor の新規設定は Inno Setup の `[Files]` でテンプレートをコピーする。ウィザードでドライブ文字または旧標準 NodeId を変更する場合は、`UpdateMonitorSettings.ps1` が UTF-8 を指定して読み込み、UTF-8 の一時ファイルに書いてから置き換える。Blazor の旧 Installer で問題となった ANSI 変換を通らないことをコード上で確認した。

## 2026-12-31 KV-8000 実機での Blazor マスタ転送

| 確認項目 | 結果 |
|---|---|
| Windows サービス | `MonoMaintOpcUa` が正常に起動 |
| 暗号化通信・ユーザー認証 | `SignAndEncrypt / Basic256Sha256 / UserName` で接続成功 |
| CSV 取り込みと PLC 転送 | 1,000件を読み込み、文字列配列を構造体メンバーに正常転送 |
| マスタ更新ハンドシェイク | 正常完了。PLC の更新結果は Status `2`（更新完了） |
| HMI | `1000／1000件`、更新完了、先頭5件の値が正しいことを確認 |

初回接続では `BadCertificateUntrusted (0x801A0000)` と `Could not verify security on OpenSecureChannel response.` が出力され、PLC の公開証明書が Blazor の `pki\rejected\certs` に保存された。対象 PLC の証明書であることを照合し、Blazor の信頼ストアへ登録した後に接続と転送が成功した。 [証明書を1件だけ追加する手順](../../samples/MonoMaintOpcUa/README.md#サーバー証明書を1件だけ登録する)

現行ライブラリを使った隔離環境の確認では、SDK が `rejected\certs` と `trusted\certs` を参照し、確認済みの1ファイルを追加すると既存の信頼済み証明書が残ることを確認した。同名ファイルは上書きせず、残りの拒否証明書は信頼ストアに追加されなかった。 [証明書のバックアップ・復元](../../plc/Keyence/KV8000/README.md#pki-のバックアップと復元)
