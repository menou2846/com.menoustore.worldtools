# Meno World Tools 使い方ガイド

各ツール・ギミックの使い方をまとめたページです。導入方法とVCCのURLは[README](../README.md#vccvrchat-creator-companionでの導入方法)を参照してください。

🔒は使用時にFANBOXのパスワード認証が必要なツール、🔓は無料のギミックです。

| 分類 | ツール | 使い始める場所 |
|---|---|---|
| ワールドギミック | 🔓 [Stage Camera Trigger](#stage-camera-trigger) | パッケージ内の `Prefabs/舞台カメラ.prefab` |
| ワールドギミック | 🔓 [Particle Range Trigger](#particle-range-trigger) | パッケージ内の `Prefabs/パーティクルコライダー.prefab` |
| ワールドギミック | 🔓 [Visitors Board](#visitors-board) | パッケージ内の `Prefabs/MenoVisitorsBoard_*.prefab` |
| ワールドギミック | 🔓 [Smart Teleport](#smart-teleport) | パッケージ内の `Prefabs/MenoSmartTeleport_*.prefab` |
| ワールドギミック | 🔓 [Voice Zone](#voice-zone) | パッケージ内の `Prefabs/MenoVoiceZone.prefab` |
| ワールドギミック | 🔓 [Reversible Panel](#reversible-panel) | パッケージ内の `Prefabs/MenoReversiblePanel_Set.prefab` |
| ワールドギミック | 🔓 [Fade Mirror](#fade-mirror) | パッケージ内の `Prefabs/MenoFadeMirror.prefab` |
| ワールドギミック | 🔓 [Program Tablet](#program-tablet) | パッケージ内の `Prefabs/StageProgramTablet_Set.prefab` |
| クレジット | 🔓 [Credit Tools](#credit-tools) | `Meno Tools > Credit` |
| ワールド軽量化 | 🔒 [Mantis LOD Batch Generator](#mantis-lod-batch-generator) | `Meno Tools > Mantis LOD一括生成` |

Prefabは、Projectウィンドウの `Packages` 内、`[worldtools]` で始まる各パッケージのフォルダにあります。

## 🔒ツールの認証

1. 🔒ツールのメニューを開くと、未認証の場合は認証ウィンドウが開きます。
2. [FANBOX](https://kannazukimenou.fanbox.cc/)の支援者限定記事にあるパスワードを入力します。
3. 認証後、もう一度メニューを開くとツールを使えます。

---

## Stage Camera Trigger

プレイヤーが範囲内にいる間だけ舞台カメラを動かし、誰もいないときの描画負荷を減らします。

1. `舞台カメラ.prefab` をシーンに配置します。Camera、Collider、スクリプトを自分で組んでも使えます。
2. カメラの映像を表示するモニターの近くにColliderを置き、`Is Trigger` をONにします。この範囲に入るとカメラが動きます。
3. `StageCameraTrigger` の `Target Camera` に舞台カメラを指定します。
4. Cameraコンポーネントは、最初からOFFにしておきます。

- 誰か1人でも範囲内にいればカメラが動き、全員が出ると止まります。
- 止まっている間は、モニターの映像が更新されません。

### 床ガイド

カメラが動く範囲を、床の枠と文字で見せる機能です。先に `Window > TextMeshPro > Import TMP Essential Resources` を実行してください。

1. トリガーのBox Colliderが付いたオブジェクトを選びます。
2. `Meno Tools > Stage Camera > 選択したトリガーに床ガイドを付ける` を押します。
3. 範囲を動かすと、枠も自動で付いてきます。文字は `_GuideLink` の `Label Text` で変えます。

## Particle Range Trigger

プレイヤーが範囲内にいる間だけパーティクルを再生し、誰もいないときの負荷を減らします。

1. 演出したい場所に `パーティクルコライダー.prefab` を配置します。空のGameObjectにBox / Sphere Colliderとスクリプトを付けても使えます。
2. Colliderの `Is Trigger` をONにし、大きさで反応する範囲を決めます。
3. `ParticleRangeTrigger` の `Target Particles` に、対象のParticleSystemを登録します。複数登録できます。
4. 各ParticleSystemの `Play On Awake` をOFFにします。

- 誰か1人でも範囲内にいれば再生し、全員が出ると止まります。
- 止まるときは、表示中のパーティクルもすぐに消えます。

## Visitors Board

文字の表示にTextMeshProを使います。先に `Window > TextMeshPro > Import TMP Essential Resources` を実行してください。

`Prefabs` の Compact / Standard / Event から選んで置きます。いま居る人と、来た人を表示します。

### 人数の推移グラフ

`MenoAttendanceTimeline.prefab`。置くだけで、その時いた人数の移り変わりを自動で記録し、グラフにします。設定やボタンはありません。記録はインスタンスが閉じると消えます。

### 日本語が□になる時

`Meno Tools > Visitors Board > 日本語が□になる時の修正` を1回押してください。

## Smart Teleport

暗転してから移動します。`MenoSmartTeleport_Interact`（押す）か `MenoSmartTeleport_Trigger`（入る）を置き、`Destination` に移動先を入れます。

## Voice Zone

文字の表示にTextMeshProを使います。先に `Window > TextMeshPro > Import TMP Essential Resources` を実行してください。

声の届く範囲を調整するギミックです。

`MenoVoiceZone.prefab`。同じ範囲の中にいる人どうしだけ、声の大きさと届く距離を変えます。他のマイクや音響ツールは要りません。

1. Prefabを置き、`Area_1` のBox Colliderを部屋や舞台の大きさに合わせます。
2. 部屋を増やす時は `Area_1` を複製し、`Panel` の `Areas` に追加します。別の範囲にいる人どうしには効きません。
3. パネル上段を押すとON/OFF、下段の − / ＋ で大きさ（1dBずつ）と距離（5mずつ）が変わります。操作は全員に反映されます。

| 項目 | 内容 |
|---|---|
| Gain | 声の大きさ。VRChatの標準は15dB |
| Far | 声が届く距離。標準は25m。小さくすると、声が外へ届きにくい部屋になります |
| Near | この距離までは声が小さくなりません。標準は0m |
| Speaker Area / Listener Area | 控室モニター。Listener側にいる人へ、Speaker側の声を届けます。どちらかが空なら無効です |

- **ワールドに1つだけ**置いてください。範囲は重ねずに置きます。
- 声を変える別のツールと同じ人に同時に使うと、こちらが手を引きます。
- 範囲から出た時とOFFにした時は、変える前の声に戻ります。

## Reversible Panel

両面パネルです。

`MenoReversiblePanel_Set.prefab`。手に持って、使うボタンで裏返せる板です。動きは各自の画面だけで、他の人には見えません。

- 絵は `MenoReversiblePanel_Front` / `_Back` のマテリアルを複製し、画像（横42:縦30）を入れて差し替えます。
- 下の看板を押すと、元の位置と表に戻ります。

## Fade Mirror

文字の表示にTextMeshProを使います。先に `Window > TextMeshPro > Import TMP Essential Resources` を実行してください。

濃さを変えられるミラーです。

`MenoFadeMirror.prefab`。鏡の表示と濃さを各自で変えられます。濃さは保存され、次に来た時も同じになります。

## Program Tablet

手に持って読める、パンフレット型のタブレットです。一人に1台ずつ出るので、ページも置き場所も各自で変えられます。

1. `StageProgramTablet_Set.prefab` をシーンに1つ置きます。入室すると、この場所に開いた状態で現れます。上のボタンを押すと、元の場所に戻ります。
2. `StageProgramTablet` の `Performance Title` に公演名を入れます。英語の題名は、子の `Reader / Reading / English title` の文字を変えます。
3. `Pages` に見開きの画像を読む順番で入れます。最初の3枚は見本です。
4. 客席など別の場所から呼び出したい時は、`StageProgramTabletAudienceButton.prefab` を置き、`Manager` に2の `StageProgramTablet` を指定します。押した人の正面に開きます。ボタンは複製して増やせます。

| 操作 | 内容 |
|---|---|
| つかむ | 本体をつかんで動かします。放した場所に残ります |
| 追従する | 自分の前に付いてきます。もう一度押すと、その場に残ります |
| ここに固定 | 今の場所で動かなくなります。もう一度押すと外れます |
| 矢印 | ページをめくります |
| 歯車 | 大きさと明るさを変えます。デスクトップでは距離と高さも変えられます |

- 画像は、見開き1枚を画像1枚で作ります。目安は横1548、縦1092です。縦横を4の倍数にすると、容量を抑えられます。
- 裏表紙を変える時は、`BackCover` のマテリアルを複製して画像を差し替え、子の `Reader / BackCover` に付けます。
- `StageProgramTabletGrip.prefab` は自動で使われる部品です。シーンには置きません。
- 題名に特殊な漢字や記号を使うと、表示されないことがあります。

## Credit Tools

文字の表示にTextMeshProを使います。先に `Window > TextMeshPro > Import TMP Essential Resources` を実行してください。

### Credit Board（クレジット掲示板）

指定された表記をそのまま貼って、掲示板を作ります。

1. `Meno Tools > Credit > Credit Board` を開き、本文に表記を貼ります。
2. プリセット（シンプル、ダーク、クラシック、小型プレート）と色や文字の大きさを選びます。右側に見本が出ます。
3. 「Sceneに生成」を押して、好きな場所へ動かします。
4. 直す時は、掲示板を選んで「選択中のBoardを読み込む」→ 変更 →「選択中のBoardを更新」を押します。

`Prefabs` に4種類の見本もあります。置いてから、同じ手順で文字を変えられます。子オブジェクトの名前は変えないでください。

### Credit Manager

シーンで使っている素材を一覧にし、作者、規約、表記の確認状況を管理して、クレジットを書き出します。シーンと素材は読むだけで、変更しません。

1. `Meno Tools > Credit > Credit Manager` を開き、「新規作成…」で保存先を選びます。
2. シーンを選んで「スキャン」を押し、見つかった素材を商品として登録します。
3. 作者、URL、指定の表記、利用条件を書き、「DBを保存」を押します。
4. 「出力」で Text / Markdown / CSV / JSON に書き出します。

規約の内容は自動では判断しません。配布ページで確かめて入力してください。

## Mantis LOD Batch Generator

選択したオブジェクトの簡略化メッシュ（LOD1 / LOD2）を作り、`LODGroup` までまとめて設定します。

**有償の[Mantis LOD Editor](http://www.mesh-online.net/mantis.html)が必要です。** このパッケージには含まれません。先に購入して `Assets` 内へインポートしてから、このツールを導入してください。入っていないとスクリプトエラーになります。

1. `Meno Tools > Mantis LOD一括生成` を開きます。
2. Hierarchyで対象のオブジェクトを選択します。親を選ぶと、子のメッシュもまとめて処理します。
3. 品質と切替しきい値を設定し、`選択中のオブジェクトに生成` を押します。

| 設定 | 初期値 | 内容 |
|---|---|---|
| LOD1 / LOD2 品質 | 50% / 20% | 小さいほど軽くなり、形が崩れやすくなります。 |
| LOD0 → LOD1 | 0.5 | 画面に占める割合がこの値より小さくなると、LOD1に切り替わります。 |
| LOD1 → LOD2 | 0.15 | 同じく、LOD2に切り替わります。 |
| LOD2 → カリング | 0.02 | 同じく、表示されなくなります。 |

- 簡略化したメッシュは `Assets/GeneratedLODs` に保存されます。元のメッシュは変更しません。
- すでに `LODGroup` が付いているオブジェクトは処理しません。
- **`Ctrl+Z` では元に戻せません。** 実行前にSceneを保存してください。戻すときは、追加された `LODGroup` と子の `LOD1` / `LOD2` を削除します。
- 細かい装飾のあるメッシュは崩れることがあるため、まず1つで試してください。

詳しくは[パッケージの説明](../packages/com.menoustore.mantislodbatch/README.md)を参照してください。
