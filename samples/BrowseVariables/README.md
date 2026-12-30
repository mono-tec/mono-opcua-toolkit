# BrowseVariables

KV-X500 シミュレータの OPC UA サーバーを読み取り専用で探索します。変数名、階層パス、NodeId、名前空間 URI 付き NodeId、データ型、ValueRank、ArrayDimensions を出力します。寸法の `0` や未設定はサーバーが長さを確定していないことを表し、配列の実要素数は `ReadWriteVariables` の値読みによって確認します。

1. KV-X500 シミュレータを起動し、OPC UA が `opc.tcp://localhost:4840` で利用できることを確認します。同梱の例は、同じ PC の承認済み検証環境で匿名の非暗号化接続を使う設定です。
2. Visual Studio で `BrowseVariables` をスタートアッププロジェクトに指定し、引数なしで F5 を押します。出力先に個人用の `settings.json` があれば優先し、なければ同梱設定を使います。
3. 公開5変数が一意に見つかった場合、末尾の `ReadWriteVariables Nodes:` に続く JSON の `Nodes` を、`samples/ReadWriteVariables/settings.json` に転記します。最初は `EnableWrites: false` で実行してください。

個別の設定が必要な場合は、`settings.example.json` を同じフォルダーの `settings.json` にコピーします。この個人設定は Git と発行物の対象外です。CLI で明示指定する場合は、ルートから次を実行します。

```powershell
dotnet run --project samples/BrowseVariables -- samples/BrowseVariables/settings.json
```

`PlcBrowseName` は既定値 `PLC` です。候補が複数ある場合は表示された名前空間 URI 付き NodeId を `PlcNodeId` に設定します。探索上限に達した場合は `MaxDepth` または `MaxBrowseNodes` を見直します。属性が取得できない場合は、該当の OPC UA StatusCode を確認してください。
