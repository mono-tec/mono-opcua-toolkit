# 構造体への移行と配布検証

## 確認済みの構成

- .NET 10 の Debug／Release ビルドは警告・エラーともに0。Release で5組の回帰テストが成功しました。
- Windows x64 の自己完結型で PC Status Monitor と MonoMaint OPC UA を発行し、既存の Inno Setup スクリプトから両方の Installer を生成しました。
- 発行済みの PC Status Monitor で停止フラグによるスキップと通信失敗時の終了を確認しました。発行済みの Blazor は構造体用の設定で起動し、CSV 取込画面の HTTP 応答を確認しました。
- BrowseVariables の実地確認では、KEYENCE の構造体メンバーの NodeId・型・アクセス権限を取得できたことが報告されています。
- 回帰テストでは、構造体を表す NodeId、読取専用ノードの保護、Heartbeat の順序、Plugin の DI 登録と Mutex、CSV の7件・1,000件・件数縮小、不正データと転送失敗・排他を検証します。
- この変更を導入した状態での KEYENCE との読み書き、PLC ラダーと HMI の反映、Windows タスク・サービスの管理者操作は実機確認が必要です。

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