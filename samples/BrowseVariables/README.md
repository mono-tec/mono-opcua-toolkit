# BrowseVariables

KV-X500 シミュレータや OPC UA 対応 PLC の公開ノードを読み取り専用で探索します。構造体とその子メンバーは、サーバーが公開した順方向の階層参照から取得します。構造体を表す Variable ノードと、そこから参照されるスカラー・配列のメンバーも表示されます。

## Visual Studio または CLI で実行する

1. KV-X500 シミュレータを起動し、OPC UA が `opc.tcp://localhost:4840` で利用できることを確認します。同梱設定は、同じ PC の承認済み検証環境で匿名の非暗号化接続を使います。
2. リポジトリの `MonoTec.OpcUa.Client.slnx` を開き、`BrowseVariables` をスタートアッププロジェクトに指定して F5 を押します。プロジェクトの `settings.example.json` を同じフォルダに `settings.json` としてコピーすると、ビルド出力にコピーされ、F5 ではそちらが優先されます。個人設定は Git と発行物の対象外です。
3. `BrowsePath` で対象メンバーを探し、`ExpandedNodeId` に表示された値を控えます。実際に公開された構造体名・階層・NodeId と、接続ユーザーの権限を確認できます。

設定ファイルを引数で指定する場合は、リポジトリのルートから実行します。

```powershell
dotnet run --project samples/BrowseVariables -- samples/BrowseVariables/settings.json
```

## 構造体と配列の探索設定

`PlcBrowseName` は既定値 `PLC` です。候補が複数ある場合や別のルートから始める場合は、サーバーから取得した名前空間 URI 付き NodeId を `PlcNodeId` に設定します。次の3項目は `Connection` と同じ階層に指定します。

```json
{
  "ExpandArrayElements": false,
  "MaxDepth": 10,
  "MaxBrowseNodes": 5000
}
```

| 項目 | 意味 |
|---|---|
| `ExpandArrayElements` | 既定値は `false`。配列本体の属性を取得し、配列の下に公開された要素への探索を省略する。 `true` にすると、サーバーが階層参照として公開する要素も探索する |
| `MaxDepth` | PLC 直下を1とする探索の深さ。指定範囲は1～32 |
| `MaxBrowseNodes` | PLC ルートを除く探索対象の上限。Variable と経由したノードを含み、同じ NodeId は一度だけ探索する。指定範囲は1～5,000 |

配列の判断には `ValueRank` と `ArrayDimensions` を使います。配列かどうかを確定できない Variable は、既定では子の探索を保留し、パスと理由を出力します。確認が必要な場合は `ExpandArrayElements: true` で再実行できます。上限に達した場合や、子の探索が失敗・保留された場合は `Browse incomplete` を表示し、それまで取得した結果を残します。Browse の続きは BrowseNext で取得し、打ち切り時は残りの継続点を解放します。[OPC UA の Variable 属性](https://reference.opcfoundation.org/specs/OPC-10000-3/5.6.2) · [BrowseNext](https://reference.opcfoundation.org/specs/OPC-10000-4/5.9.3)

## NodeId・型・権限の読み方

- `BrowsePath` は PLC ルートからたどった階層です。 `BrowseName` は参照されたノード名、`DisplayName` は表示名、`NodeClass` はノード種別です。
- `NodeId` は現在のセッションでの識別子です。JSON への転記には、名前空間番号の代わりに URI を使用する `ExpandedNodeId` を使います。構造体メンバーでも、表示された値をそのまま控えてください。
- `DataType` は型の NodeId と取得できた型名です。 `ValueRank` の `-1` はスカラー、正の値は配列の次元数です。 `ArrayDimensions` の `0` はサーバーが最大長を指定していないことを表します。
- `AccessLevel` はサーバー側の値属性に対するアクセス、`UserAccessLevel` は現在の接続ユーザーのアクセスです。どちらも `Read / Write` などの表記とビット値を表示します。取得できなかった属性は StatusCode とその16進値で確認できます。

末尾の `Browse variable catalog:` には各変数の `BrowsePath` と `ExpandedNodeId` が JSON で出ます。同じ BrowseName のメンバーは階層で照合してください。構造体の PC 監視・マスタ変数がグループごとに一意に見つかると、`Structured ReadWriteVariables settings:` に対応する `Nodes`／`Master.Nodes` が出ます。ReadWriteVariables の設定へ必要な部分を転記してください。従来の PC 監視用5変数が一意に見つかると、従来形式の `ReadWriteVariables Nodes:` も出ます。パスが曖昧なグループと探索が不完全な結果では、設定用のグループは生成されません。