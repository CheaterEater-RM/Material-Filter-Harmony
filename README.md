# Material Filter

Filter stored equipment by the material they are made from — in stockpiles, bills, and apparel policies.

A RimWorld 1.6 mod by Kami Katze, forked by CheaterEater. Fork of [Kami Katze's Material Filter](https://steamcommunity.com/sharedfiles/filedetails/?id=1541305730), rewritten to use Harmony (no HugsLib dependency) with performance and QoL improvements.

## Changes from Old
- Now uses Harmony alone without HugsLib
- Performance improvements and minor bugfixes
- Search functionality within filter window

## Notes

- The original mod's save key format is preserved, so existing material filter settings remain compatible
- Safe mod removal is supported after loading and re-saving once with this Harmony version, which migrates material filter data out of vanilla special-filter references
- The popup now renders native in-game material icons with search.

## License

GPL-3.0

## Documentation

Design, filtering semantics, visibility settings and save boundaries: Garden note `design-material-filter` (`garden/design/material-filter/design-material-filter.md`).