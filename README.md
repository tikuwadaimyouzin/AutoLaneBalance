# AutoLaneBalance

Cities: Skylines IIの交差点で、車線接続を自動配分するModです。通常の一方通行・双方向道路と、その混在を扱います。

Automatic lane balancing for ordinary one-way, two-way and mixed intersections. Requires Traffic; existing manual connections are protected.

## 必要環境

- Cities: Skylines II 1.7系。
- Traffic **0.2.14**（Paradox Mods **80095**）を有効にしてください。対応外バージョンでは自動処理を開始しません。
- ローカルビルドにはCities: Skylines IIのModding Toolchainと.NET SDKが必要です。ゲーム・TrafficのDLLはこのリポジトリに同梱しません。

## 動作

- デフォルトで有効。ロード後に既存の対象交差点を順次確認し、新設・改築時は道路確定後の車線生成が完了してから配分します。1更新の配分と再生成は合計最大8交差点です。
- 3〜4本の道路が交わる通常の交差点が対象。進入・流出車線は実際の向きで分け、対向側の車線を受入先に混ぜません。
- 流出先の受入幅に応じて配分します。受入総数に余裕があれば方向別の割当元車線数を受入車線数以下に抑えます。全体で不足する場合は各受入車線の負担を均等にする合流を使います。
- 各方向からその道路の全流出車線へ接続します。直進・右左折の兼用は受入上限内で作り、狭い側道の内側境界を直進にも使います。同条件の端数は直進を優先します。
- 3車線から直進・右折の2方向へ進む場合、受入数が許せば「直進｜直進＋右折｜右折」。左折は左右反転します。
- 一方通行7車線から直進7・左折3へ進む場合は「左折｜左折＋直進｜直進×5」。等幅7車線同士の2方向は基本的に直進4・右左折3です。
- バス用の通行は通常配分へ追加。自転車の通行種別を区別し、路面電車の既存軌道接続を保持します。受入上限によって必要なバス経路や固定軌道を削除しません。

## 設定と保護

ゲームのオプションにある **Auto lane balance** で有効化・既存交差点の再走査・詳細ログを切り替えられます。

既存のTraffic手動設定は上書きしません。`Remove all connections`の空の接続指定も保護します。選択時にTrafficが作る設定0件のバッファは手動編集とは扱いません。

自動設定にはスナップショットを保存し、更新時も完全に未編集と確認できるものだけを再計算します。由来が確認できない設定やTraffic Lights Enhancementの手動方向指定も保護します。

Trafficの **Reset to vanilla** は、自動分散が有効なら完了後に再び自動配分されます。バニラへ戻す場合は先にAutoLaneBalanceを無効にしてください。Modを無効化・削除しただけでは既存の接続は戻りません。接続自体はTrafficの保存データとして残ります。

## 対象外・制限

ラウンドアバウト、地下・高架、鉄道・地下鉄、右左折禁止などを含む交差点、単一車線を双方向に共用する特殊車線は対象外です。通常の双方向道路の片側車線とは区別します。

配分は車線数と通行可能な方向に基づく静的なものです。実交通量・右左折需要・信号待ちに応じた動的最適化や、車両が次の目的地のために同じ車線を選ぶ問題までは扱いません。

## ビルド・検証

Toolchainが設定するユーザー環境変数（`CSII_TOOLPATH`、`CSII_MANAGEDPATH`、`CSII_USERDATAPATH`）を使います。

```powershell
dotnet run --project Tests -c Release -p:NuGetAudit=false
.\build.ps1
```

`build.ps1`は導入済みTraffic.dllを探し、ゲームのローカル`Mods/AutoLaneBalance`へ成果物を配置します。DLL更新のためゲームを終了してから実行してください。Traffic.dllを指定する場合は`-TrafficAssemblyPath '.../Traffic.dll'`を使用します。

ゲームDLLがない環境でも、次の順序付き配分互換検証を実行できます。

```powershell
dotnet run --project Benchmarks -c Release -- --verify-only
```

[開発・性能測定](PERFORMANCE.md)には計測方法・結果・コード構成を記載しています。[変更履歴](CHANGELOG.md)も参照してください。

## 問題を調べる場合

ゲームデータフォルダーの`Logs/AutoLaneBalance.log`に結果を記録します。通常ログは集計・反映確認・失敗を記録し、**詳細ログ**を有効にすると道路ごとの方向別割当・車線番号・選択情報も記録します。
