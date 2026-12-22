# Unity incident scene audio

自作の合成音。録音と外部素材を使わないので、ゲーム共通クレジット(tauri/src/data/credits.ts)には載せない。

| ファイル | 用途 |
| --- | --- |
| siren-fire.ogg | 火災の現場の消防車のサイレンと鐘 |
| siren-police.ogg | 犯罪の現場のパトカーのサイレン |

12秒の継ぎ目のないループ。Ogg Vorbis品質3・44.1kHz・モノラル、-24 LUFS。Unity AudioImporterはCompressed In Memory・モノラル強制(同じクリップを複数の現場で同時に3D再生するため、Streamingにしない)。IncidentSceneManagerが現場をConstructionAmbienceへ登録し、停車位置から3Dループ再生する。
