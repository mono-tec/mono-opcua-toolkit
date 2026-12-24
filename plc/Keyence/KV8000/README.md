# KV-8000 と KV STUDIO の接続確認

キーエンスの製品仕様では、KV-8000 **CPU 実機**は内蔵 Ethernet ポートで UA TCP バイナリの OPC UA サーバー機能を提供します。接続先形式は `opc.tcp://[IPアドレス]:[ポート]` です。変数編集ダイアログで公開対象の変数と読み書き許可を設定できます。 [KV-8000 製品・仕様](https://www.keyence.co.jp/products/controls/plc-building/kv-8000)

KV STUDIO のシミュレータが外部 OPC UA クライアント向けにリッスンする条件や、同一 PC に限定されるかは、今回参照できた公式資料では確認できませんでした。以下は KV STUDIO が入った Windows PC 上で対応可否を判定する手順です。

## KV STUDIO 側の準備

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

## クライアント側の判定

1. 同じ PC でクライアントのローカル JSON に、確認した URL とセキュリティ設定を入れます。`None / Anonymous` のみが提示されると確認できた場合は、隔離した同一 PC 上の試験に限って `AllowUnencryptedLoopback` を `true` にします。
2. `ReadNodeId` が `null` の状態で [接続確認コマンド](../../../README.md#接続確認) を実行します。Discovery でポリシーが一致しない場合は、サーバーの公開エンドポイントと匿名認証の設定を確認します。暗号化接続では双方の信頼登録済み証明書を確認します。
3. `Connected`、`Objects` の一覧、`Read` と `Close` の `Good`、終了コード `0` を記録します。
4. 変数公開を検証する場合は、サーバーが公開した検証用変数の NodeId をブラウズで確認し、`ReadNodeId` に設定して再実行します。KV STUDIO の初期値と読み取り結果を照合します。Objects 直下より深いノードには、アドレス空間を掘り下げられる OPC UA クライアントを使って NodeId を確認します。

待ち受けを確認できない場合は、KV STUDIO の版、CPU 機種、設定ポート、ヘルプの記載、開始前後の PID、クライアントのエラーを記録し、キーエンスにシミュレータの外部接続対応を問い合わせる際の情報にします。OPC Foundation 参照サーバーでの確認結果は別途記録できます。 [OPC Foundation のローカル接続例](https://github.com/OPCFoundation/UA-.NETStandard/blob/master/docs/GettingStarted.md)
