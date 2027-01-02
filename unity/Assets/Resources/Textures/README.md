# テクスチャの出所

| ファイル | 内容 | 出所 | ライセンス |
| --- | --- | --- | --- |
| `cliff-rock-albedo.png` | 崖用岩肌アルベド(Rock051 2K Color) | https://ambientcg.com/a/Rock051 | CC0 1.0 (商用利用可・クレジット不要) |
| `cliff-rock-normal.png` | 崖用岩肌法線マップ(Rock051 2K NormalGL) | https://ambientcg.com/a/Rock051 | CC0 1.0 (商用利用可・クレジット不要) |
| `ground-sand-albedo.jpg` | 砂の地面(Aerial Beach 01 2K Diffuse、作者 Rob Tuytel)。砂漠・雪原の濃淡と、沿岸の砂浜・海底の砂に使う | https://polyhaven.com/a/aerial_beach_01 | CC0 1.0 (商用利用可・クレジット不要) |
| `ground-dry-grass-albedo.jpg` | 枯れ草の地面(Withered Grass 2K Diffuse、作者 Charlotte Baglioni)。乾燥地に使う | https://polyhaven.com/a/withered_grass | CC0 1.0 (商用利用可・クレジット不要) |
| `ground-grid-albedo.png` | 灰色のグリッド床のアルベド(50m周期・10m副グリッド)。グリッド地表種別に使う | 自作(手続き生成) | 自作 |
| `grass-blades.png` | 地表に残す葉の明暗。4m周期の線形データで、Rに草原、Gに湿潤な草地、Bに半乾燥地を格納 | 自作(`GroundGrassMesh` の接写用メッシュを真上から投影し、最上面の頂点色と高さから手続き生成) | 自作 |
| `collapsed-rubble-albedo.png` | 倒壊した建物の瓦礫のアルベド(6m周期) | 自作(手続き生成。非公開の制作ツール `genesis-gallery` の `pipeline/jobs/build_collapsed_rubble_texture.py`) | 自作 |
| `collapsed-rubble-normal.png` | 倒壊した建物の瓦礫の法線マップ(6m周期、NormalGL) | 同上 | 自作 |
| `collapsed-sand-albedo.png` / `collapsed-sand-normal.png` | 倒壊した建物の砂の山のアルベドと法線マップ(3m周期、NormalGL) | 同上 | 自作 |
| `site-grass-albedo.png` / `site-grass-normal.png` | 建物の敷地の芝生（BD_GRASS）のアルベドと法線マップ（4m周期、NormalGL） | 自作（手続き生成。非公開の制作ツール `genesis-gallery` の `pipeline/jobs/build_site_grass_textures.py`） | 自作 |
| `graffiti-atlas.png` | 治安の悪い区画の壁に重ねる落書き(4列4段。Aが塗料の濃さ) | 自作(手続き生成。非公開の制作ツール `genesis-gallery` の `pipeline/jobs/build_street_decay_textures.py`) | 自作 |
| `path-ballast-albedo.png` / `path-ballast-normal.png` / `path-ballast-height.png` | 線路バラスト(PATH_ROADBED)のアルベド・法線マップ・高さ(2m周期、NormalGL) | 自作(手続き生成。非公開の制作ツール `genesis-gallery` の `pipeline/jobs/build_path_surface_textures.py`) | 自作 |
| `path-concrete-albedo.png` / `path-concrete-normal.png` | パス共通コンクリート(PATH_CONCRETE、4m周期)と枕木(MAT_RAIL_SLEEPER、2m周期)のアルベドと法線マップ(NormalGL) | 同上 | 自作 |
| `path-asphalt-albedo.png` / `path-asphalt-normal.png` | 舗装アスファルト(PATH_ASPHALT)のアルベド濃淡と法線マップ(2m周期、NormalGL)。アルベドの濃淡はレールの踏面(PATH_RAIL)の筋にも使う | 自作(手続き生成。非公開の制作ツール `genesis-gallery` の `pipeline/jobs/build_path_surface_textures.py`) | 自作 |
| `path-dirt-detail.png` | 地面、舗装路、未舗装路(PATH_SAND)、道床と枕木、道路工事(ConstructionPathDirt)、建設現場の投光器(RoadLights)で使う土と小石。2m周期の線形データで、RGに法線用の傾き、Bに明暗を格納 | 自作(手続き生成。非公開の制作ツール `genesis-gallery` の `pipeline/jobs/build_path_dirt_detail.py`) | 自作 |

- 崖テクスチャは `TerrainManager.EnsureCliffTextures` が **このファイル名を前提に** `Resources.Load` するため、リネームする場合はコード側も変更すること。
- 地面テクスチャは `GroundCoverPalette`(`Resources/Terrain/GroundCoverPalette.asset` とコード既定値 `GroundCoverProfile.CreateDefaults`)が `Textures/ground-*` のパスで参照する。リネームする場合は両方を直すこと。砂浜の砂には `TerrainManager.EnsureCliffTextures` も `ground-sand-albedo` を名指しで読む。
- 地面テクスチャの平均輝度(リニア)はプロファイルの `textureLuminance` に書いてある。差し替えたら測り直すこと(濃淡だけを使う種別の明るさの基準になる)。
- 法線マップはOpenGL(Y+)規約の `NormalGL` を使用している。差し替える際もY+規約のものを選ぶこと(DirectX規約だと凹凸が反転する)。
- 法線マップのインポート設定は Texture Type = Normal map 必須(.metaで設定済み)。
