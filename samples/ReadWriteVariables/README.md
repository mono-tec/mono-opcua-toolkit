# ReadWriteVariables

OPC UA の読み取り、型付き Write、項目別 StatusCode と読み戻しを確認する Run Once サンプルです。[構造体用設定](settings.structure.example.json) は PC 監視の UInt16、Boolean、UInt16[8] と、マスタ用の String[1000]、件数・ハンドシェイク変数を使います。[従来形式の設定](settings.example.json) では個別のグローバル変数も扱えます。

## Visual Studio と JSON 設定

1. `MonoTec.OpcUa.Client.slnx` で `ReadWriteVariables` をスタートアッププロジェクトにし、引数なしで F5 を押します。構造体用の読取専用サンプルが使われます。
2. 別の接続先や NodeId で確認する場合は、設定例から `settings.local.json` を作り、Visual Studio の起動引数に絶対パスを1つ指定します。CLI でも指定できます。
3. [BrowseVariables](../BrowseVariables/README.md) の `ExpandedNodeId` を転記します。構造体の親ではなく、各メンバーに割り当てられた NodeId を使います。旧グローバル変数を使う場合は従来形式の設定例を指定します。

```powershell
dotnet run --project samples/ReadWriteVariables -- samples/ReadWriteVariables/settings.structure.example.json
```

| 項目 | 内容 |
|---|---|
| `Nodes` | PC 監視用の5ノード。既存のキー名は維持。マスタだけの試験ではセクションを省略 |
| `Master.Nodes` | `Values`、`Count`、`Request`、`Complete`、`Status`。PC 監視だけの試験では `Master` を省略 |
| `EnableWrites` | 既定は `false`。PC 監視の書き込みを許可するときは、試験値とともに明示設定 |
| `TestValues`、`UseBatchWrite` | PC 監視の時刻8要素と状態3ワードの試験値。書き込みは `true` で一括、`false` で個別 |
| `Master.EnableArrayWrite`、`Master.TestValues` | `EnableWrites` と両方が `true` のときだけ、指定した1～1,000件の半角英数字（各1～5文字）を String[1000] に書く。未使用要素は空文字 |

## 書き込み検証

PLC と HMI の試験環境を確認し、同じノードに送信する PC Status Monitor のタスクや Blazor の転送を止めてから実行します。書き込み対象の `UserAccessLevel` を確認し、読み取り専用のノードや権限が不明なノードへの書き込みは行いません。

- PC 監視は4項目の Write がすべて Good で、型と値の読み戻しが一致した場合に Heartbeat を反転します。Heartbeat の書き込み結果と読み戻しも確認します。応答が不明な場合は、PLC 側の状態を確認してから再試験してください。
- マスタ配列の単体試験では、更新要求・完了が OFF の状態で String[1000] を書き、全要素を読み戻します。件数・更新要求・完了・更新状態は読み取りのみです。PLC に取り込み確定を要求する試験は Blazor の転送で行います。
- OPC UA の読み戻し結果に加え、KV STUDIO で PLC の受信領域と確定値を確認してください。

終了コードは `0` が検証と切断の成功、`1` が通信・検証失敗、`2` が引数・設定エラーです。