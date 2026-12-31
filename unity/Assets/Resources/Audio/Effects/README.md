# 単発効果音

## 実績解除の花火

`achievement-cheer.ogg` は [250603_201156-10_FR_Long_cheering — kevp888 (Kevin Luce) / Freesound](https://freesound.org/people/kevp888/sounds/861348/) の冒頭9.2秒を使う。[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) で、ゲーム内の表記は `tauri/src/data/credits.ts` にある。音量を6 dB下げ、実績表示に合わせて5秒目からフェードアウトする。

`firework-burst.ogg` は、玉が開く瞬間に鳴らす1.25秒のモノラル音。Steam向けの生成AI利用記録として、OpenAI Soundで生成した破裂音と低い衝撃音をFFmpegで重ね、音量と余韻を調整した素材である。歓声には生成音を含めていない。

## building-explosion.ogg

`building-explosion.ogg` は、民間建物の爆破操作が成功したときだけ `VisualEffectManager.PlayExplosion` から再生する。

- 原音: [Explode001 — mitchelk / Freesound](https://freesound.org/people/mitchelk/sounds/136765/)
- ライセンス: [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)。2026-09-23に配布ページを確認。商用利用・改変・再配布可。
- 原本: `136765__mitchelk__explode001.wav`、44.1 kHz / 16 bit / stereo、4.054694秒、715,324 bytes。
- 配布用: 44.1 kHz / mono / Ogg Vorbis quality 4、35,450 bytes。長さと音量は維持し、3D発音体向けにモノラル化。原本WAVはリポジトリに含めない。
- Unityでは短い単発音の遅延を避けるため、Decompress On Load・Preload Audio Dataを使用する。
- ゲーム内の掲載データは `tauri/src/data/credits.ts`。

```powershell
ffmpeg -i 136765__mitchelk__explode001.wav -map_metadata -1 -ac 1 -ar 44100 -c:a libvorbis -q:a 4 building-explosion.ogg
```

## transit-point-place.ogg

`transit-point-place.ogg` は、公共交通の路線設置エディタ(`TransitPlanManager`)で停留所・経由点を置いたとき(クリックでの追加・挿入と、ドラッグで動かして離したとき)に再生する。UIの操作音なので2Dで鳴らし、音量はUIの効果音設定(`ambience:volume`)に従う。

- 原音: [drip.wav — Nightflame / Freesound](https://freesound.org/people/Nightflame/sounds/188642/)
- ライセンス: [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)。2026-09-26に配布ページを確認。商用利用・改変・再配布可。
- 原本: `188642__nightflame__drip.wav`、44.1 kHz / 16 bit / mono、0.081秒、7,172 bytes(配布ページの長さ0:00.080・7.0 KBと一致)。
- 配布用: 44.1 kHz / mono / Ogg Vorbis quality 4、4,162 bytes。長さと音量は維持。原本WAVはリポジトリに含めない。
- Unityでは短い単発音の遅延を避けるため、Decompress On Load・Preload Audio Dataを使用する。
- ゲーム内の掲載データは `tauri/src/data/credits.ts`。

```powershell
ffmpeg -i 188642__nightflame__drip.wav -map_metadata -1 -ac 1 -ar 44100 -c:a libvorbis -q:a 4 transit-point-place.ogg
```

## trash.ogg

`trash.ogg` は、ブルドーザー（オブジェクト撤去）モード（`RemovalManager`）で空き区画・計画中オブジェクト・地形プロップを削除したときに再生する。UI の操作音なので 2D で鳴らし、音量は UI の効果音設定（`ambience:volume`）に従う。

- 原音: [trash.wav — dullbananas / Freesound](https://freesound.org/s/540877/)
- ライセンス: [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)
- 原本: `trash.wav`、48 kHz / 24 bit / mono、0.449秒、64,782 bytes。
- 配布用: 44.1 kHz / mono / Ogg Vorbis quality 4、9,191 bytes。長さと音量は維持。原本WAVはリポジトリに含めない。
- Unityでは短い単発音の遅延を避けるため、Decompress On Load・Preload Audio Dataを使用する。
- ゲーム内の掲載データは `tauri/src/data/credits.ts`。

```powershell
ffmpeg -i trash.wav -map_metadata -1 -ac 1 -ar 44100 -c:a libvorbis -q:a 4 trash.ogg
```

## confirm.ogg

`confirm.ogg` は、市長室などの建物内部モード（`InteriorMode`）で操作対象（ホットスポット）のクリック・長押し確定を行った瞬間に再生する。UI の操作音なので 2D で鳴らし、音量は UI の効果音設定（`ambience:volume`）に従う。

- 原音: [VS Button Click 04 — Vilkas_Sound / Freesound](https://freesound.org/s/707041/)
- ライセンス: [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)
- 変換元: `tauri/src/assets/sounds/confirm.mp3`、44.1 kHz / stereo / 320 kbps MP3、1.045秒、41,935 bytes。
- 配布用: 44.1 kHz / mono / Ogg Vorbis quality 4、12,126 bytes。長さと音量は維持。
- Unityでは短い単発音の遅延を避けるため、Decompress On Load・Preload Audio Dataを使用する。
- ゲーム内の掲載データは `tauri/src/data/credits.ts`。

```powershell
ffmpeg -i confirm.mp3 -map_metadata -1 -ac 1 -ar 44100 -c:a libvorbis -q:a 4 confirm.ogg
```

## turn-signal.ogg

`turn-signal.ogg` は、手動運転中の乗り物のウインカー(`TurnSignalHud`)が点灯・消灯するたびに鳴らすリレーの音。2Dで鳴らし、音量はUIの効果音設定（`ambience:volume`）に従う。消灯時はコード側で音程を下げる。

外部素材も音声の生成AIも使わず、減衰する正弦波を下の式(AIの補助で作成)で重ねて合成した自作の音。44.1 kHz / mono / 0.08秒。Unityでは短い単発音の遅延を避けるため、Decompress On Load・Preload Audio Dataを使用する。

```sh
ffmpeg -f lavfi -i "aevalsrc='0.55*(0.5*sin(2*PI*1900*t)*exp(-t/0.004)+0.6*sin(2*PI*3400*t)*exp(-t/0.0025)+0.35*sin(2*PI*5200*t)*exp(-t/0.0012)+0.45*sin(2*PI*620*t)*exp(-t/0.008)+gte(t,0.007)*0.35*sin(2*PI*2600*(t-0.007))*exp(-(t-0.007)/0.002))':s=44100:d=0.08" -map_metadata -1 -ac 1 -c:a libvorbis -q:a 4 turn-signal.ogg
```
