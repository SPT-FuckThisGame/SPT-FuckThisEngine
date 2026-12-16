# Changelog

Fuck This Engine is a development prototype and subject to change: features may fall out, get integrated into another mod or not work properly.

## 0.1.0 (experimental)

First testing release.

- **Audio follows the free camera.** In free camera or spectator mode (also after death or extraction), sound occlusion, the indoor/outdoor mix and ambience use where the camera is, not where your body is. Helmet and face-cover muffling is dropped while detached; a worn headset keeps working.
- **Room culling follows the free camera.** Building interiors, room lights and terrain switch for the camera's position, so flying into a building no longer shows it empty.
- **Gunshot sound repair.** Shots no longer cut out or go silent beyond 100 m on weapons whose sound data has missing distance bands, suppressed weapons included. Wrong clips on the RPK-16, suppressed AK-74M, AKS-74U and suppressed HK 416 are fixed. Switching the setting off restores the game's original sounds.
- **Burst tails on the beat.** The tail after a held full-auto burst starts on the beat of the playing loop (vanilla was off for the M60, the AK-74 family, the suppressed MP9 and the suppressed Glock 17/18C).
- **Far single shots keep their tail** beyond about 340 m instead of being cut off; other players' shots are no longer lost while spatial audio is still starting up.
- **Gunshots stay muffled behind walls** for their whole tail, and the reverb of other characters' shots now follows the wall muffling too.
- **Bullet crack on every round** of someone else's full-auto burst, not only the first.
- **Far shots between indoors and outdoors are muffled** with distance (from 100 m, full at 400 m, tunable), so a shooter deep inside a building no longer sounds like he's in the open.
- **The ground stops reshaping as you walk.** Outdoor terrain is drawn with much less simplification, so hills and ditches no longer visibly change shape as you approach them (tunable, at some GPU cost).
- Debug: optional sound probe that logs how gunshots were handled.
