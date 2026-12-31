# KV-8000 と KV STUDIO の接続確認

キーエンスの製品仕様では、KV-8000 **CPU 実機**は内蔵 Ethernet ポートで UA TCP バイナリの OPC UA サーバー機能を提供します。接続先形式は `opc.tcp://[IPアドレス]:[ポート]` です。変数編集ダイアログで公開対象の変数と読み書き許可を設定できます。 [KV-8000 製品・仕様](https://www.keyence.co.jp/products/controls/plc-building/kv-8000)

## KV-8000 実機の設定

以下は PcStatusMonitor の KV-8000 実機検証に用いた KV-STUDIO の設定です。MonoMaint OPC UA でも同じ暗号化・認証の組み合わせで接続とマスタ転送を確認しました。

| 項目 | 検証時の値 |
|---|---|
| OPC UA サーバー | 使用する |
| PLC の IP アドレス／OPC UA ポート | PLC に割り当てた IPv4 アドレス／`4840` |
| 有効なセキュリティ設定 | `Basic256Sha256 / SignAndEncrypt`。その他のセキュリティポリシーは無効 |
| 証明書格納ストレージ | CPU メモリ |
| クライアント証明書の自動信頼 | 検証時のみ有効。本番では対象クライアントの公開証明書を個別に確認して登録 |
| 匿名ログイン | 無効 |
| ユーザー認証 | 検証用のユーザー名とパスワードを登録 |

検証では、KV-STUDIO の転送対象にユニット設定情報を含め、PLC を PROGRAM モードにして転送しました。サーバー証明書の生成を求められた際に自己署名証明書を生成しました。PLC からの証明書・秘密鍵のエクスポートは実施していません。設備への反映は導入先の運転・停止手順に従ってください。 [キーエンスの PLC マニュアル一覧](https://www.keyence.co.jp/support/user/controls/plc/manual/)

PC 側でも `EndpointUrl`、モード、ポリシー、認証方式、`AllowUnencryptedLoopback` を実機に合わせます。初回接続の手順はアプリごとの README を参照してください。 [PcStatusMonitor](../../../samples/PcStatusMonitor/README.md#実機) · [MonoMaint OPC UA](../../../samples/MonoMaintOpcUa/README.md#opc-ua-接続設定)

### 証明書の保守運用

| 作業 | 確認事項 |
|---|---|
| PLC の交換・証明書の再生成 | 新しいサーバー公開証明書の拇印を信頼できる別経路で確認し、各クライアントの `pki\trusted\certs` に登録します。旧証明書が不要になったら信頼ストアから外します。PLC 側でも運用に使うクライアントの信頼設定を確認します。 |
| PC の交換 | アプリのクライアント識別子には PC 名が含まれます。交換先でクライアント証明書が新しく生成された場合は、PLC に新しい公開 `.der` を登録し、移行確認後に旧証明書の信頼を解除します。新 PC の PKI に対象 PLC の公開証明書も登録します。 |
| アプリケーションの更新 | 両アプリの更新 Installer は ProgramData の PKI を保持します。更新前にバックアップを取り、更新後に同じ PKI を参照していることと再接続を確認します。 |
| 有効期限 | サーバー・クライアント双方の有効期限と PC・PLC の時刻を確認します。更新・再生成する場合は、期限前に相手側の信頼設定も更新します。 |
| 検証用・本番用の認証情報 | 本番では設備ごとに管理された認証情報を使用します。パスワード、秘密鍵、運用設定はアクセスを制限し、Git や公開ログに含めないでください。 |

証明書ファイルの内容は Windows の証明書ビューアーや `certutil -dump` で確認できます。信頼登録は、別経路で確認した拇印と一致した対象の公開証明書に限ります。 [Microsoft の証明書確認コマンド](https://learn.microsoft.com/ja-jp/windows-server/administration/windows-commands/certutil#-dump)

#### PKI のバックアップと復元

1. PcStatusMonitor は定期タスクを無効にして実行中の処理の終了を待ちます。Blazor は進行中の転送が終わってから Windows サービスを停止します。
2. 対象アプリの `pki` をフォルダ構成ごと、アクセス制限された保管先にバックアップします。アプリの公開証明書 `certs` と対応する秘密鍵 `private`、信頼済み公開証明書 `trusted\certs` の対応が分かるように、アプリ名、対象設備、証明書の拇印・期限を控えます。
3. 同じアプリ環境に復元するときは、まず現行の PKI を保全し、元の PKI パスと実行アカウントの権限を確認します。クライアントの証明書と秘密鍵を復元する場合は、対応する組を同じバックアップから取り出します。信頼済み公開証明書は現在も有効で対象と照合できたものだけを `trusted\certs` に追加し、既存のファイルを保持します。`rejected\certs` は拒否記録として扱います。
4. タスクまたはサービスを再開し、接続と予定した読み書きができることを確認します。PC を交換して別のクライアント証明書になった場合は、PLC 側の信頼も更新します。

## シミュレータでの確認

KV STUDIO のシミュレータが外部 OPC UA クライアント向けにリッスンする条件や、同一 PC に限定されるかは、今回参照できた公式資料では確認できませんでした。以下は KV STUDIO が入った Windows PC 上で対応可否を判定する手順です。

### KV STUDIO 側の準備

1. KV STUDIO のバージョンを記録し、CPU 機種を KV-8000 にした検証専用プロジェクトを用意します。
2. キーエンスの KV-8000 向け OPC UA マニュアルと、インストール済み KV STUDIO のヘルプで、自分のバージョンにおけるシミュレータの通信制限を確認します。OPC UA サーバー設定が表示される場合は有効化し、ポート、セキュリティモードとポリシー、匿名セッションの可否を記録します。 [キーエンスの PLC マニュアル一覧](https://www.keyence.co.jp/support/user/controls/plc/manual/)
3. 変数編集ダイアログで検証用のグローバル変数を1つ作り、固定の初期値を設定します。OPC UA の公開設定が利用できる場合は読み取りを許可します。初回は標準のサーバー時刻でも確認できるため、変数の公開が未設定でも接続判定を進められます。
4. シミュレータ開始前と開始後で TCP の待ち受けを比較します。次の `4840` は確認例です。設定やヘルプに記載されたポートに置き換えます。

```powershell
$port = 4840
Get-NetTCPConnection -State Listen -LocalPort $port -ErrorAction SilentlyContinue |
    Select-Object LocalAddress, LocalPort, OwningProcess
Test-NetConnection -ComputerName 127.0.0.1 -Port $port
```

`OwningProcess` の PID を `Get-Process -Id <PID>` で照合します。待ち受けが現れない場合は、シミュレータモード、設定の反映、ポート、IPv4／IPv6 のバインド、対象バージョンの機能制限を確認してください。TCP 接続成功は、対象プロセスが OPC UA のセッションを受け付けることまで保証しません。

### クライアント側の判定

1. 同じ PC でクライアントのローカル JSON に、確認した URL とセキュリティ設定を入れます。`None / Anonymous` のみが提示されると確認できた場合は、隔離した同一 PC 上の試験に限って `AllowUnencryptedLoopback` を `true` にします。
2. `ReadNodeId` が `null` の状態で [接続確認コマンド](../../../README.md#接続確認) を実行します。Discovery でポリシーが一致しない場合は、サーバーの公開エンドポイントと匿名認証の設定を確認します。暗号化接続では双方の信頼登録済み証明書を確認します。
3. `Connected`、`Objects` の一覧、`Read` と `Close` の `Good`、終了コード `0` を記録します。
4. 変数公開を検証する場合は、サーバーが公開した検証用変数の NodeId をブラウズで確認し、`ReadNodeId` に設定して再実行します。KV STUDIO の初期値と読み取り結果を照合します。Objects 直下より深いノードには、アドレス空間を掘り下げられる OPC UA クライアントを使って NodeId を確認します。

待ち受けを確認できない場合は、KV STUDIO の版、CPU 機種、設定ポート、ヘルプの記載、開始前後の PID、クライアントのエラーを記録し、キーエンスにシミュレータの外部接続対応を問い合わせる際の情報にします。OPC Foundation 参照サーバーでの確認結果は別途記録できます。 [OPC Foundation のローカル接続例](https://github.com/OPCFoundation/UA-.NETStandard/blob/master/docs/GettingStarted.md)
