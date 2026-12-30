# Backup of the wiki

A full copy of the [Phantasy Star Universe Private Server MA wiki](https://phantasystartuniversema.miraheze.org), so that nothing is lost if the site ever goes away.

This branch holds only the wiki. The game's server and tools are on the [main branch](https://github.com/NexGenProjects/psu-360-beta-private-server).

| What | Where |
|---|---|
| Every page, one readable file each | `pages/` |
| Every picture, as it is on the wiki | `files/` |
| The same pages, ready to load into a wiki | `import/` |
| Which file is which page, and the day it was saved | `index.json` |

## Putting the wiki back

You need to be an administrator of the wiki (any MediaWiki site works).

1. Upload the pictures from `files/` (Special:Upload, or `maintenance/importImages.php` on a server of your own).
2. Open Special:Import and load the files from `import/` one after the other. The last ones hold the look of the wiki.
3. Set the front page to "Main Page" if it isn't already.

Not in here: older versions of the pages, user accounts, and the settings of the wiki site itself.

## Getting only the server, without this backup

The pictures make this branch big. To fetch just the server and tools:

```
git clone --single-branch https://github.com/NexGenProjects/psu-360-beta-private-server.git
```

## Rights

The texts are free to share under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Who wrote what is in each page's history on the wiki. Phantasy Star Universe and its pictures belong to SEGA. This is a fan project.
