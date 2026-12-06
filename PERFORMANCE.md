# 開発と性能測定

## 再現手順

```powershell
# ゲームDLL不要：4,557ケースの順序付き配分互換検証
dotnet run --project Benchmarks -c Release -- --verify-only

# 計算時間と現在スレッドの確保量
dotnet run --project Benchmarks -c Release

# ゲームの列挙型・保存保護ポリシーなどを含む全回帰テスト
dotnet run --project Tests -c Release -p:NuGetAudit=false
```

互換検証の基準は0.4.6（commit `28a1ce8`）。方向別割当・出力順・端点・Unsafe判定を含むハッシュは`8F4976B42B2BCF55`です。意図的な配分仕様変更の場合のみ基準値を見直してください。

## 計測条件

.NET 8.0.34 / Release / 同一PC。入力は流入・流出1〜7車線の2方向・3方向とバス混在の4,557ケースです。ウォームアップ3巡後、各サンプル5巡（22,785計算）、5サンプルの中央値を使用します。入力生成とハッシュ計算は測定区間に含めません。

初回の同一条件比較：

| 指標 | 0.4.6 | 最適化後 |
|---|---:|---:|
| 22,785計算の中央値 | 83.89 ms | 24.58 ms |
| 1計算あたりのマネージド確保 | 7,230 B | 1,043 B |
| 配分ハッシュ | `8F4976B42B2BCF55` | `8F4976B42B2BCF55` |

これは純粋な計算の.NET 8マイクロベンチマークです。ゲームのUnity/Mono上でのFPS、フレーム時間、ECSの処理コストを測定した結果ではありません。時間はJITやPC負荷で変動します。

## 実装上の整理

- `JunctionPlan`：受入幅に応じた割当と兼用。小さな移動リストを直接走査・整列し、LINQのグループ・順序付け用確保を減らしています。
- `LanePlan`：単調な1対多・多対1の組合せ。配分側は中間Listを作らずストリームとして利用します。
- `PublicRoadPlan`：通常配分にバス経路を追加。バス流入がなければ重複索引を作りません。
- `BalanceSystem`：ロード・有効状態・キューの実行。`RoadCommitSystems`は道路確定の前後、`RoadChangeCollectorSystem`は車線生成完了後のイベントを扱います。
- `BalanceSystem.Planning` / `.Roads`：実車線の読取、計算への変換、接続の組立と検証。
- `BalanceSystem.Storage` / `.RoadCommit`：保存スナップショットと手動保護。内容は毎回読み直し、子エンティティ索引で照合します。
- `BalanceSystem.LaneVerification` / `.ApproachDirections`：生成結果と方向表示の同期。作業用コレクションを再利用します。
- `BalanceSystem.Traffic`：選択・Reset to vanillaの連携。

型の有無はECSアーキタイプ単位で記録しますが、接続スナップショットが一致したという結果はキャッシュしません。型構成が変われば別のキーになり、ロード時に消去します。作業領域はシステムの主スレッドでのみ使い、各検証の前に消去します。

配分のAlgorithmVersionは14、保存用コンポーネントの型名・フィールドは変更していません。性能改善だけを理由に既存の自動設定を再生成しません。
