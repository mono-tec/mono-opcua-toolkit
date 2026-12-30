# ReadWriteVariables

KV-X500 の検証用 OPC UA ノードを使い、単一・一括 Read、型付き Write、項目別 StatusCode、読み戻しを確認するコンソールサンプルです。送信は1回で終了します。

## 設定と起動

1. このフォルダーの `settings.example.json` を `settings.json` にコピーします。`Nodes` の5件は KV-X500 シミュレータで確認済みです。別の環境を使う場合は `BrowseVariables` で確認した NodeId に差し替えます。
2. Visual Studio で `ReadWriteVariables` をスタートアッププロジェクトに設定し、起動引数を空欄にして F5 で実行します。ビルドで `settings.json` が出力先にコピーされます。この設定は Git と発行物の対象外です。
3. CLI で設定ファイルを指定する場合は、リポジトリのルートから次を実行します。

```powershell
dotnet run --project samples/ReadWriteVariables -- samples/ReadWriteVariables/settings.json
```

## 検証手順

- 最初は `EnableWrites: false` で実行します。時刻8要素の `UInt16[]`、状態3ワードの `UInt16`、Heartbeat の `Boolean` を単一・一括の両方で読み、型と結果を確認します。
- 書き込みは、管理者指定のシミュレータと試験用ノードに限ります。PC Status Monitor など他の送信元を停止してから、`TestValues` を設定し、`EnableWrites: true` にします。時刻欄は8個の試験値を PLC と取り決めた添字順で指定します。例の値は時刻の添字仕様を定義しません。
- `UseBatchWrite: false` で4項目を個別に、`true` で一括で書き込みます。各モードを別々に実行してください。4項目の Write がすべて Good で読み戻しも一致したときだけ、Heartbeat の現在値を読んで反転し、読み戻します。
- 失敗時に一部の公開変数へ試験値が残る場合があります。Heartbeat 応答が不明な場合は自動再試行を行いません。再実行の前に PLC 側の状態を確認してください。
- OPC UA からの読み戻しに加え、KV STUDIO で受信パルスと確定値を確認します。公開変数の読み戻しだけでは PLC 内部での受信確定は確認できません。

ログには各通信処理の開始・終了、所要時間、取得できた StatusCode を表示します。終了コードは `0` が検証・切断成功、`1` が通信・検証失敗、`2` が引数・設定の不正です。

関連: [#1 型と項目別ステータス](https://github.com/mono-tec/mono-lib-opcua-client/issues/1) · [#3 基本通信](https://github.com/mono-tec/mono-lib-opcua-client/issues/3)
