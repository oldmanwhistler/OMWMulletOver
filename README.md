# [OMW] Mullet Over (Mull It Over)

- EN: Adds a random chance that a mental break will be replaced by a bad haircut. Just like real life.
- ZH: 增加精神崩溃被糟糕发型替代的随机概率。就像现实生活一样。
- KO: 정신 이상이 무작위로 엉망인 헤어스타일로 대체될 확률을 추가합니다. 현실에서도 그렇듯이요.
- JA: 精神崩壊がランダムでひどい髪型に置き換わる確率を追加します。まるで現実のように。
- RU: Добавляет случайный шанс, что психический срыв будет заменён неудачной стрижкой. Прямо как в реальной жизни.
- ES: Añade una probabilidad aleatoria de que una crisis mental sea reemplazada por un mal corte de pelo. Como en la vida real.
- FR: Ajoute une chance aléatoire qu'une crise mentale soit remplacée par une mauvaise coupe de cheveux. Comme dans la vraie vie !

## What You Get

- Configurable change that a mental break is replaced with a bad haircut.
- Mod settings for preventing mental breaks completely based on the the colony size (e.g. solo runs, caravans).
- Mod settings for configuring the chance to replace a mental break with a haircut.
- Mod settings for selecting the bad haircuts based on mental break intensity.
- No additional hair styles, but works with any modded hair styles.
- Works with any mental breaks from other mods.

[YouTube](https://youtu.be/29xkBk3Olhc)

![Mental break becomes a haircut](https://raw.githubusercontent.com/oldmanwhistler/OMWMulletOver/refs/heads/main/Docs/images/hair_during.png)

![Mental break can randomly be replaced by a bad haircuts](https://raw.githubusercontent.com/oldmanwhistler/OMWMulletOver/refs/heads/main/Docs/images/change.png)

## Mod Settings

[Full documentation for all of the mod settings](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/ModSettings.md). This README only contains the overview.

### Mod Setting: Hair Minimum

Configure a minimum colony size where if you are less than or equal to this size then all mental breaks will become bad haircuts. Useful for solo runs, caravans, etc.

### Mod Setting: Mental Break

Each mental break has a configurable chance from 0% to 100% for a pawn to avoid the mental break by giving themselves a bad haircut.

- Minor breaks default to 30%, Major breaks default to 15%, Extreme breaks default to 5%.
- Setting a mental break to 100% means it will always be replaced by a bad haircut. Useful for disabling specific mental breaks like "Give Up and Leave".
- Supports all mental breaks added by other mods.

### Mod Setting: Hair Trigger

For each hair style, select what mental break intensity can trigger that hair style. Supports all modded hair styles.

### Mod Setting: Hairarchy

Show all of the hair styles configured for each mental break intensity. Visualize what you have configured.

### Mod Setting: Dye Hard

Choose which random hair colours are allowed. Hair will only be dyed if there is dye available.

### Mod Setting: Perm-uation

Play with randomizing hair styles for different mental break intensities. Visualize what you have configured.

### Mod Setting: Prepare for Mod Removal

A button that will stop all jobs/mental breaks and set the chances of a bad haircut to 0 so you can safely save and remove this mod.

## Inspiration

BetMGM's "mullet over" ad campaign. [Bangs therapy trope](https://www.theatlantic.com/technology/archive/2020/01/bangs-therapy-meme-breakdown-haircut-history/605341/)

## Requirements

- Ideology DLC
  
## Supported Mods

- These hair mods will automatically add hairs to the default minor, major, and extreme pools. They are not required.
  - Anomaly DLC - Adds cultist and ghoul hairs to the defaults pools.
  - [Vanilla Hairs Expanded](https://steamcommunity.com/sharedfiles/filedetails/?id=1888705256) - 710k subs
  - [Hard Times: Hair and Beards](https://steamcommunity.com/sharedfiles/filedetails/?id=3092175321) - 122k subs
  - [Roo's HD Hairstyles (continued)](https://steamcommunity.com/sharedfiles/filedetails/?id=3559870636) - 6k subs+
  - [Rusty's Hair](https://steamcommunity.com/sharedfiles/filedetails/?id=3636356090) - 38k subs
  - [Absolute Legends: Hair](https://steamcommunity.com/sharedfiles/filedetails/?id=2195744587) - 31k subs  
  - I *highly recommend* "Absolute Legends: Hair" and "Rusty's Hairs".
- [List of Ideology style station mods tested for compatibility](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/Compatibility.md)
- [List of hair mods considered as default bad haircuts](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/HairMods.md)
- [XML API for adding support from other mods](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/API.mod)

## Technical Details

- Safe to add to save.
- Use the "Prepare for mod removal" button before removing from a save.
- Tested with [656 mods](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/tests/Modlist.md).

### Patches

- Patches "Snap Out!" so Snap Out doesn't try to calm down a bad haircut.

### Compatibility

Works with Vanilla Traits Expanded, Dubs Break Mod, SF Grim Reality, Therapy, Progression Therapy, Configurable Mental Breaks, Chill the Fork Out, No Slave Mental Breaks, Mood, Mental Breaks and many more.

[Update-to-date compatibility list on GitHub](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/Compatibility.md)

## Language Support

- English with machine translations for Simplified Chinese, Korean, Japanese, Russian, Spanish, and French.

## Links

- [Changelog](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/CHANGELOG.md)
- [Steam](https://steamcommunity.com/sharedfiles/filedetails/?id=3856536292)
- [GitHub](https://github.com/oldmanwhistler/OMWMulletOver)
- [AI Disclosure](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/Docs/AI.md)
- [MIT License](https://github.com/oldmanwhistler/OMWMulletOver/blob/main/LICENSE)

![Splash](https://raw.githubusercontent.com/oldmanwhistler/OMWMulletOver/refs/heads/main/Docs/images/Splash-big.png)

keywords: mental break, mood, catharsis, haircuts, hair style, leave britney alone, tantrum, sad wanderer
