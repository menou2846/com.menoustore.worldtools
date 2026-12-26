# Meno World Tools 使い方ガイド

各ツール・ギミックの使い方をまとめたページです。導入方法とVCCのURLは[README](../README.md#vccvrchat-creator-companionでの導入方法)を参照してください。

🔒は使用時にFANBOXのパスワード認証が必要なツール、🔓は無料のギミックです。

| 分類 | ツール | 使い始める場所 |
|---|---|---|
| ワールドギミック | 🔓 [Stage Camera Trigger](#stage-camera-trigger) | パッケージ内の `Prefabs/舞台カメラ.prefab` |
| ワールドギミック | 🔓 [Particle Range Trigger](#particle-range-trigger) | パッケージ内の `Prefabs/パーティクルコライダー.prefab` |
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
