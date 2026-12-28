# Voice-over line text (MA-015)

Inventory of every shipped `vo_*.ogg` voice line: file, native `sounddef.mdl` sound id, spoken text when an in-repo source pairs the caption with the sound, and status. The voice captions (MA-016) show this text: after a change here, run `scripts/generate-voice-captions.py` to rebuild the data file the client ships.

## Sources and method

- **Shipped files:** actual files in `src/Allegiance.ClientCore.MonoGame/Content/Sounds/` matching `vo_*.ogg` (**486** files; `dn_vo_*.ogg` is out of scope). `src/Allegiance.ClientCore.MonoGame/Content/voice-over-manifest.txt` has 509 entries total, of which 484 are `vo_*`; it is stale by two shipped files: `vo_ma_noImeanit.ogg` and `vo_sal_quit.ogg`. `voice-over-missing.txt` still lists `vo_ma_noimeanit` and `vo_ma_woopie`.
- **Sound ids:** `sounddef.mdl` definitions of the form `<soundName> = SerializedSound(... ImportWave("vo_..."))`; the definition line is cited beside each sound id. Some waves are reused by more than one definition, so all are listed.
- **Text — quick chat:** `src/Allegiance.ClientCore.MonoGame/Content/quickchat.mdl` `SonicChatVoice(<soundIdent>, "<caption>")` entries, resolved through `sounddef.mdl` (active, uncommented declarations only). `src/Allegiance.ClientCore.Game/QuickChat/QuickChatEntry.cs:31-33` identifies this string as the spoken caption sent as the chat message. A file can have several captions; all are listed in source order.
- **Text — training narration:** `src/Allegiance.ClientCore.Game/TrainingSlideData.cs:88` pairs `"Miner reporting for duty."` with the native slide sound symbol `droneReport4Duty`; the matching sounddef definition `droneReport4DutySound` (`sounddef.mdl:730`) imports `vo_miner_report4duty`. The row uses that caption.
- **Not used as spoken text:** companion chat strings and comments in `src/Allegiance.Core/Sim/Ship.cs` / `DroneChatterCue.cs` are messages *sent with* a SoundID, not transcripts of the recording. One SoundID can carry several different messages (for example `vo_request_miner` is sent with `"Miner requesting He3 asteroid."` at `Ship.cs:9108`, and `vo_cover_builder` with `"Constructor heading for cover."` at `Ship.cs:9623`, while `DroneChatterCue.cs:26-27,45-46` gives different native wording). No other exact caption-to-voice pairing was found, so those rows stay **needs listening**.
- **`vo_sal_quit.ogg`:** shipped and compiled, but no `sounddef.mdl` definition maps it (native `salQuitSound` maps to `vo_sal_mia` at `sounddef.mdl:827`). It therefore has no sounddef sound id and needs listening.
- **Played or only shipped:** the tables say what a file is, not whether the game plays it. `vo_sal_cloakdisengage`, `vo_destroy_carrier`, the miner's and the constructors' "destroyed" lines were shipped but never played until CS1 (`docs/reports/SIZES_AND_SOUNDS_CS1.md`).

Short source names in the tables refer to these repo-relative paths: `quickchat.mdl` = `src/Allegiance.ClientCore.MonoGame/Content/quickchat.mdl`; `sounddef.mdl` = `src/Allegiance.ClientCore.MonoGame/Content/sounddef.mdl`; `TrainingSlideData.cs` = `src/Allegiance.ClientCore.Game/TrainingSlideData.cs`.

## Summary

| Category | Files | Text from data | Needs listening |
|---|---:|---:|---:|
| Player chat (voice macros) | 230 | 229 | 1 |
| Community quick-chat pack | 69 | 69 | 0 |
| Announcer (SAL) | 75 | 0 | 75 |
| Station alerts — under attack | 23 | 0 | 23 |
| Station alerts — destroyed | 25 | 0 | 25 |
| Station alerts — captured | 18 | 0 | 18 |
| Station alerts — critical | 1 | 0 | 1 |
| Builder / constructor | 17 | 0 | 17 |
| Miner | 9 | 1 | 8 |
| Construction requests | 9 | 0 | 9 |
| Objective status | 5 | 0 | 5 |
| Match timer | 5 | 0 | 5 |
| **Total** | **486** | **299** | **187** |

Total vo files: **486** · rows with text: **299** · rows needing listening: **187** (188 files without a quick-chat caption, minus the one training-narration caption).

## Rows by category

### Player chat (voice macros) (230 files; 229 text from data, 1 needs listening)

Player quick-chat and voice-macro lines (`vo_player_*`). Text is the native `SonicChatVoice` caption.

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_player_aaaaoooo.ogg` | `voAaaaOooo` (`sounddef.mdl:628`) | "Aaaaaaahhh!" | `quickchat.mdl:328` | text from data |
| `vo_player_acknowledged.ogg` | `voAcknowledgedSound` (`sounddef.mdl:457`) | "Acknowledged!" | `quickchat.mdl:109` | text from data |
| `vo_player_affirmative.ogg` | `voAffirmativeSound` (`sounddef.mdl:458`) | "Affirmative!" | `quickchat.mdl:106` | text from data |
| `vo_player_aintnothin.ogg` | `voAintNoThinSound` (`sounddef.mdl:572`) | "Ain't no thang." | `quickchat.mdl:272` | text from data |
| `vo_player_alephmined.ogg` | `voAlephMinedSound` (`sounddef.mdl:431`) | "Aleph is mined" | `quickchat.mdl:169` | text from data |
| `vo_player_almosthadyou.ogg` | `voAlmostHadYouSound` (`sounddef.mdl:472`) | "Almost had you." | `quickchat.mdl:193` | text from data |
| `vo_player_argh.ogg` | `voArghSound` (`sounddef.mdl:602`) | "Deeg, dah, dog!" | `quickchat.mdl:302` | text from data |
| `vo_player_attack.ogg` | `voAttackSound` (`sounddef.mdl:404`) | "Attack enemy fighter"<br>"Attack enemy capital ship"<br>"Attack enemy base"<br>"Attack!" | `quickchat.mdl:98`<br>`quickchat.mdl:99`<br>`quickchat.mdl:100`<br>`quickchat.mdl:343` | text from data |
| `vo_player_attackbase.ogg` | `voAttackBaseSound` (`sounddef.mdl:512`) | "Attack base." | `quickchat.mdl:213` | text from data |
| `vo_player_attackbomber.ogg` | `voAttackBomberSound` (`sounddef.mdl:533`) | "Attack bombers." | `quickchat.mdl:234` | text from data |
| `vo_player_attackcapital.ogg` | `voAttackCapitalSound` (`sounddef.mdl:527`) | "Attack capital ship." | `quickchat.mdl:228` | text from data |
| `vo_player_attackconstuctor.ogg` | `voAttackConstructorSound` (`sounddef.mdl:514`) | "Attack constructor." | `quickchat.mdl:215` | text from data |
| `vo_player_attackdefender.ogg` | `voAttackDefenderSound` (`sounddef.mdl:517`) | "Attack defenders." | `quickchat.mdl:218` | text from data |
| `vo_player_attackfighter.ogg` | `voAttackFighterSound` (`sounddef.mdl:521`) | "Attack fighters." | `quickchat.mdl:222` | text from data |
| `vo_player_attackinterceptor.ogg` | `voAttackInterceptorSound` (`sounddef.mdl:523`) | "Attack Interceptors." | `quickchat.mdl:224` | text from data |
| `vo_player_attackminer.ogg` | `voAttackMinerSound` (`sounddef.mdl:530`) | "Attack miners." | `quickchat.mdl:231` | text from data |
| `vo_player_attackripcord.ogg` | `voAttackRipcordSound` (`sounddef.mdl:535`) | "Attack teleport (ripcord)." | `quickchat.mdl:236` | text from data |
| `vo_player_attackscout.ogg` | `voAttackScoutSound` (`sounddef.mdl:544`) | "Attack scouts." | `quickchat.mdl:245` | text from data |
| `vo_player_attackstealth.ogg` | `voAttackStealthSound` (`sounddef.mdl:538`) | "Attack Stealths." | `quickchat.mdl:239` | text from data |
| `vo_player_attacktarget.ogg` | `voAttackTargetSound` (`sounddef.mdl:403`) | "Attack my target!" | `quickchat.mdl:101` | text from data |
| `vo_player_attacktower.ogg` | `voAttackTowerSound` (`sounddef.mdl:546`) | "Attack towers." | `quickchat.mdl:247` | text from data |
| `vo_player_attacktransport.ogg` | `voAttackTransportSound` (`sounddef.mdl:541`) | "Attack transport." | `quickchat.mdl:242` | text from data |
| `vo_player_awesome.ogg` | `voAwsomeSound` (`sounddef.mdl:387`) | "Awesome!" | `quickchat.mdl:135` | text from data |
| `vo_player_basecaptured.ogg` | `voBaseCapturedSound` (`sounddef.mdl:432`) | "Base captured" | `quickchat.mdl:170` | text from data |
| `vo_player_baseunderattack.ogg` | `voBaseUnderAttackSound` (`sounddef.mdl:562`) | "Our base in under attack.  Request assistance." | `quickchat.mdl:263` | text from data |
| `vo_player_bomberwaiting.ogg` | `voBomberWaitingSound` (`sounddef.mdl:433`) | "Bomber waiting for turret gunners" | `quickchat.mdl:175` | text from data |
| `vo_player_bye.ogg` | `voByeSound` (`sounddef.mdl:388`) | "Ba-bye." | `quickchat.mdl:136` | text from data |
| `vo_player_cantholdem.ogg` | `voCantHoldEmSound` (`sounddef.mdl:495`) | "I can't hold 'em!" | `quickchat.mdl:345` | text from data |
| `vo_player_capshipwaiting.ogg` | `voCapShipWaitingSound` (`sounddef.mdl:434`) | "Cap ship waiting for turret gunners" | `quickchat.mdl:186` | text from data |
| `vo_player_changedsettings.ogg` | `voChangedSettingsSound` (`sounddef.mdl:598`) | "Settings have changed." | `quickchat.mdl:298` | text from data |
| `vo_player_changethemap.ogg` | `voChangeTheMapSound` (`sounddef.mdl:593`) | "Change the map." | `quickchat.mdl:293` | text from data |
| `vo_player_checkwing.ogg` | `voCheckWingSound` (`sounddef.mdl:601`) | "Check your wing assignment." | `quickchat.mdl:301` | text from data |
| `vo_player_comebackandfight.ogg` | `voComeBackAndFightSound` (`sounddef.mdl:473`) | "Come back and fight!" | `quickchat.mdl:195` | text from data |
| `vo_player_comeondown.ogg` | `voComeOnDown` (`sounddef.mdl:614`) | "Come on down!" | `quickchat.mdl:313` | text from data |
| `vo_player_complete.ogg` | `voCompleteSound` (`sounddef.mdl:459`) | "Complete" | `quickchat.mdl:161` | text from data |
| `vo_player_constructorlaunching.ogg` | `voConstructorLaunchingSound` (`sounddef.mdl:554`) | "Constructor launching now." | `quickchat.mdl:255` | text from data |
| `vo_player_cool.ogg` | `voCoolSound` (`sounddef.mdl:460`) | "Cool." | `quickchat.mdl:163` | text from data |
| `vo_player_coupleminutes.ogg` | `voCoupleMinutesSound` (`sounddef.mdl:589`) | "It'll be a couple more minutes." | `quickchat.mdl:289` | text from data |
| `vo_player_coverme.ogg` | `voCoverMeSound` (`sounddef.mdl:405`) | "Cover me" | `quickchat.mdl:113` | text from data |
| `vo_player_dang.ogg` | `voDangSound` (`sounddef.mdl:389`) | "Dang!" | `quickchat.mdl:137` | text from data |
| `vo_player_deathbecomesyou.ogg` | `voDeathBecomesYouSound` (`sounddef.mdl:474`) | "Death becomes you." | `quickchat.mdl:196` | text from data |
| `vo_player_defend.ogg` | `voDefendSound` (`sounddef.mdl:406`) | "Defend fighter"<br>"Defend capital ship"<br>"Defend!" | `quickchat.mdl:95`<br>`quickchat.mdl:96`<br>`quickchat.mdl:344` | text from data |
| `vo_player_defendbase.ogg` | `voDefendBaseSound` (`sounddef.mdl:402`) | "Defend base."<br>"All pilots defend our base" | `quickchat.mdl:97`<br>`quickchat.mdl:148` | text from data |
| `vo_player_defendbomber.ogg` | `voDefendBomberSound` (`sounddef.mdl:534`) | "Defend bombers." | `quickchat.mdl:235` | text from data |
| `vo_player_defendcapital.ogg` | `voDefendCapitalSound` (`sounddef.mdl:528`) | "Defend capital ship." | `quickchat.mdl:229` | text from data |
| `vo_player_defendconstuctor.ogg` | `voDefendConstructorSound` (`sounddef.mdl:515`) | "Defend constructor." | `quickchat.mdl:216` | text from data |
| `vo_player_defenddefender.ogg` | `voDefendDefenderSound` (`sounddef.mdl:518`) | "Defend defenders." | `quickchat.mdl:219` | text from data |
| `vo_player_defendfighter.ogg` | `voDefendFighterSound` (`sounddef.mdl:522`) | "Defend fighters." | `quickchat.mdl:223` | text from data |
| `vo_player_defendinterceptor.ogg` | `voDefendInterceptorSound` (`sounddef.mdl:524`) | "Defend Interceptors." | `quickchat.mdl:225` | text from data |
| `vo_player_defendminer.ogg` | `voDefendMinerSound` (`sounddef.mdl:531`) | "Defend miners." | `quickchat.mdl:232` | text from data |
| `vo_player_defendripcord.ogg` | `voDefendRipcordSound` (`sounddef.mdl:536`) | "Defend teleport (ripcord)." | `quickchat.mdl:237` | text from data |
| `vo_player_defendscout.ogg` | `voDefendScoutSound` (`sounddef.mdl:545`) | "Defend scouts." | `quickchat.mdl:246` | text from data |
| `vo_player_defendstealth.ogg` | `voDefendStealthSound` (`sounddef.mdl:539`) | "Defend Stealths." | `quickchat.mdl:240` | text from data |
| `vo_player_defendtower.ogg` | `voDefendTowerSound` (`sounddef.mdl:547`) | "Defend towers." | `quickchat.mdl:248` | text from data |
| `vo_player_defendtransport.ogg` | `voDefendTransportSound` (`sounddef.mdl:542`) | "Defend transport." | `quickchat.mdl:243` | text from data |
| `vo_player_deploymines.ogg` | `voDeployMinesSound` (`sounddef.mdl:564`) | "Deploy mines." | `quickchat.mdl:265` | text from data |
| `vo_player_deployprobes.ogg` | `voDeployProbesSound` (`sounddef.mdl:563`) | "Deploy probes." | `quickchat.mdl:264` | text from data |
| `vo_player_didyoucopy.ogg` | `voDidYouCopy` (`sounddef.mdl:635`) | "Did you copy?" | `quickchat.mdl:337` | text from data |
| `vo_player_doah.ogg` | `voDoahSound` (`sounddef.mdl:390`) | "Doah." | `quickchat.mdl:139` | text from data |
| `vo_player_donatecredits.ogg` | `voDonateCreditsSound` (`sounddef.mdl:407`) | "Donate me your credits." | `quickchat.mdl:119` | text from data |
| `vo_player_donateinvestor.ogg` | `voDonateInvestorSound` (`sounddef.mdl:507`) | "Donate your money to the investor!" | `quickchat.mdl:209` | text from data |
| `vo_player_enemyhasflag.ogg` | `voEnemyHasFlagSound` (`sounddef.mdl:435`) | "Enemy has a flag" | `quickchat.mdl:174` | text from data |
| `vo_player_escortbuilder.ogg` | `voEscortBuilderSound` (`sounddef.mdl:408`) | "Escort Builder" | `quickchat.mdl:115` | text from data |
| `vo_player_escortminer.ogg` | `voEscortMinerSound` (`sounddef.mdl:409`) | "Escort Miner" | `quickchat.mdl:122` | text from data |
| `vo_player_everyoneready.ogg` | `voEveryoneReadySound` (`sounddef.mdl:585`) | "Everybody ready?" | `quickchat.mdl:285` | text from data |
| `vo_player_fiesty.ogg` | `voFiestySound` (`sounddef.mdl:461`) | "Fiesty!" | `quickchat.mdl:164` | text from data |
| `vo_player_findalephs.ogg` | `voFindAlephsSound` (`sounddef.mdl:410`) | "Find alephs." | `quickchat.mdl:133` | text from data |
| `vo_player_findcarbonacous.ogg` | `voFindCarbonacousSound` (`sounddef.mdl:411`) | "Find carbonaceous asteroid." | `quickchat.mdl:124` | text from data |
| `vo_player_findenemy.ogg` | `voFindEnemySound` (`sounddef.mdl:412`) | "Find enemy." | `quickchat.mdl:116` | text from data |
| `vo_player_findfreakinbase.ogg` | `voFindFreakinBaseSound` (`sounddef.mdl:556`) | "Yo, go find their crib." | `quickchat.mdl:257` | text from data |
| `vo_player_findhelium.ogg` | `voFindHeliumSound` (`sounddef.mdl:413`) | "Find helium asteroid." | `quickchat.mdl:118` | text from data |
| `vo_player_findiron.ogg` | `voFindIronSound` (`sounddef.mdl:415`) | "Find Nickle Iron" | `quickchat.mdl:123` | text from data |
| `vo_player_findlava.ogg` | `voFindLavaSound` (`sounddef.mdl:414`) | "Find Lava" | `quickchat.mdl:126` | text from data |
| `vo_player_findminer.ogg` | `voFindMinerSound` (`sounddef.mdl:567`) | "Find their miners." | `quickchat.mdl:267` | text from data |
| `vo_player_findprobes.ogg` | `voFindProbesSound` (`sounddef.mdl:416`) | "Find Probes" | `quickchat.mdl:125` | text from data |
| `vo_player_findsilicon.ogg` | `voFindSiliconSound` (`sounddef.mdl:568`) | "Find silicon asteroid." | `quickchat.mdl:268` | text from data |
| `vo_player_finduranium.ogg` | `voFindUraniumSound` (`sounddef.mdl:569`) | "Find uranium asteroid." | `quickchat.mdl:269` | text from data |
| `vo_player_follow.ogg` | `voFollowSound` (`sounddef.mdl:417`) | "Follow me!"<br>"Come along" | `quickchat.mdl:103`<br>`quickchat.mdl:104` | text from data |
| `vo_player_formate.ogg` | `voFormateSound` (`sounddef.mdl:419`) | "Formate" | `quickchat.mdl:121` | text from data |
| `vo_player_formonmywing.ogg` | `voFormOnMyWingSound` (`sounddef.mdl:418`) | "Form on my wing"<br>"Form on my wing" | `quickchat.mdl:105`<br>`quickchat.mdl:132` | text from data |
| `vo_player_foundaleph.ogg` | `voFoundAlephSound` (`sounddef.mdl:436`) | "Found aleph" | `quickchat.mdl:190` | text from data |
| `vo_player_foundcarbonacous.ogg` | `voFoundCarbonacousSound` (`sounddef.mdl:437`) | "Found Carbonacous" | `quickchat.mdl:183` | text from data |
| `vo_player_foundenemybase.ogg` | `voFoundEnemyBaseSound` (`sounddef.mdl:439`) | "I've found their base." | `quickchat.mdl:187` | text from data |
| `vo_player_foundenemyconstruct.ogg` | `voFoundEnemyConstructSound` (`sounddef.mdl:553`) | "Found enemy constructor.  Request assistance." | `quickchat.mdl:254` | text from data |
| `vo_player_foundenemyminer.ogg` | `voFoundEnemyMinerSound` (`sounddef.mdl:561`) | "Found enemy miners.  Request assistance." | `quickchat.mdl:262` | text from data |
| `vo_player_foundenemyships.ogg` | `voFoundEnemyShipsSound` (`sounddef.mdl:438`) | "Found enemy ships" | `quickchat.mdl:173` | text from data |
| `vo_player_foundhelium.ogg` | `voFoundHeliumSound` (`sounddef.mdl:440`) | "Found Helium" | `quickchat.mdl:176` | text from data |
| `vo_player_foundiron.ogg` | `voFoundIronSound` (`sounddef.mdl:442`) | "Found Nickel Iron" | `quickchat.mdl:189` | text from data |
| `vo_player_foundlava.ogg` | `voFoundLavaSound` (`sounddef.mdl:441`) | "Found Lava" | `quickchat.mdl:192` | text from data |
| `vo_player_getoffme.ogg` | `voGetOffMeSound` (`sounddef.mdl:420`) | "Get them off me!" | `quickchat.mdl:134` | text from data |
| `vo_player_gimmesomething.ogg` | `voGimmeSomethingSound` (`sounddef.mdl:488`) | "Gimme something to shoot at" | `quickchat.mdl:155` | text from data |
| `vo_player_gogogo.ogg` | `voGoGoGoSound` (`sounddef.mdl:421`) | "Go Go Go!" | `quickchat.mdl:117` | text from data |
| `vo_player_gotcha.ogg` | `voGotchaSound` (`sounddef.mdl:609`) | "I gotcha.  Hold still (come to me)." | `quickchat.mdl:308` | text from data |
| `vo_player_gototeamonly.ogg` | `voGoToTeamOnlySound` (`sounddef.mdl:599`) | "Go to team-only comms." | `quickchat.mdl:299` | text from data |
| `vo_player_gunnerready.ogg` | `voGunnerReadySound` (`sounddef.mdl:603`) | "Gunner ready." | `quickchat.mdl:303` | text from data |
| `vo_player_haveanartifact.ogg` | `voHaveAnArtifactSound` (`sounddef.mdl:496`) | — | — | needs listening |
| `vo_player_havecapitols.ogg` | `voHaveCapsSound` (`sounddef.mdl:453`) | "They have capitols" | `quickchat.mdl:178` | text from data |
| `vo_player_haveshipyard.ogg` | `voHaveShipyardSound` (`sounddef.mdl:452`) | "They have a shipyard" | `quickchat.mdl:184` | text from data |
| `vo_player_headback.ogg` | `voHeadBackSound` (`sounddef.mdl:422`) | "Head back to base"<br>"Head back to base" | `quickchat.mdl:92`<br>`quickchat.mdl:114` | text from data |
| `vo_player_heeheehee.ogg` | `voHeeHeeHee` (`sounddef.mdl:615`) | "Heh, heh, heh..." | `quickchat.mdl:314` | text from data |
| `vo_player_hellyeah.ogg` | `voHellYeahSound` (`sounddef.mdl:573`) | "Hell yeah!" | `quickchat.mdl:273` | text from data |
| `vo_player_hi.ogg` | `voHiSound` (`sounddef.mdl:391`) | "Hey, wassup?" | `quickchat.mdl:140` | text from data |
| `vo_player_holdup.ogg` | `voHoldUpSound` (`sounddef.mdl:423`) | "Hold up" | `quickchat.mdl:128` | text from data |
| `vo_player_holdurehorses.ogg` | `voHoldYourHorsesSound` (`sounddef.mdl:588`) | "Hold your horses...." | `quickchat.mdl:288` | text from data |
| `vo_player_howdthatfeel.ogg` | `voHowdThatFeelSound` (`sounddef.mdl:476`) | "How did that feel?" | `quickchat.mdl:198` | text from data |
| `vo_player_howwasthat.ogg` | `voHowWasThat` (`sounddef.mdl:616`) | "How was zat?" | `quickchat.mdl:315` | text from data |
| `vo_player_imbusy.ogg` | `voImBusySound` (`sounddef.mdl:462`) | "I'm busy" | `quickchat.mdl:162` | text from data |
| `vo_player_imclueless.ogg` | `voImCluelessSound` (`sounddef.mdl:594`) | "I'm new, and I'm clueless." | `quickchat.mdl:294` | text from data |
| `vo_player_imissed.ogg` | `voIMissed` (`sounddef.mdl:617`) | "I missed!" | `quickchat.mdl:317` | text from data |
| `vo_player_imonit.ogg` | `voImOnItSound` (`sounddef.mdl:463`) | "I'm on it" | `quickchat.mdl:167` | text from data |
| `vo_player_inbound.ogg` | `voInboundSound` (`sounddef.mdl:464`) | "Inbound" | `quickchat.mdl:165` | text from data |
| `vo_player_inboundenemybomb.ogg` | `voInboundBombSound` (`sounddef.mdl:605`) | "Inbound enemy bomber!" | `quickchat.mdl:305` | text from data |
| `vo_player_inboundenemycap.ogg` | `voEnemyCapSound` (`sounddef.mdl:444`) | "Inbound enemy cap ship!" | `quickchat.mdl:171` | text from data |
| `vo_player_inboundenemyfight.ogg` | `voEnemyFightersSound` (`sounddef.mdl:445`) | "Inbound enemy fighters" | `quickchat.mdl:177` | text from data |
| `vo_player_inboundenemytrans.ogg` | `voEnemyTransSound` (`sounddef.mdl:443`) | "Inbound enemy transport" | `quickchat.mdl:188` | text from data |
| `vo_player_iquit.ogg` | `voIQuit` (`sounddef.mdl:618`) | "I quit." | `quickchat.mdl:318` | text from data |
| `vo_player_isourbaseclear.ogg` | `voIsOurBaseClearSound` (`sounddef.mdl:446`) | "Is our base clear?" | `quickchat.mdl:185` | text from data |
| `vo_player_ispdrop.ogg` | `voISPDropSound` (`sounddef.mdl:584`) | "Sorry ya'll, my ISP dropped me." | `quickchat.mdl:284` | text from data |
| `vo_player_itslate.ogg` | `voItsLateSound` (`sounddef.mdl:595`) | "It's late ... gotta go.  Night ya'll." | `quickchat.mdl:295` | text from data |
| `vo_player_joiningturret.ogg` | `voJoiningTurretSound` (`sounddef.mdl:509`) | "I'll be on your turret in a few seconds." | `quickchat.mdl:211` | text from data |
| `vo_player_justasec.ogg` | `voJustASecSound` (`sounddef.mdl:590`) | "Just a sec ... waiting for a couple more people." | `quickchat.mdl:290` | text from data |
| `vo_player_kinguniverse.ogg` | `voKingUniverseSound` (`sounddef.mdl:606`) | "I'm the King of the Hill!" | `quickchat.mdl:306` | text from data |
| `vo_player_laylow.ogg` | `voLayLowSound` (`sounddef.mdl:560`) | "Lay low and go for constructors." | `quickchat.mdl:261` | text from data |
| `vo_player_likelambs.ogg` | `voLikeLambsSound` (`sounddef.mdl:477`) | "Like lambs to the slaughter." | `quickchat.mdl:201` | text from data |
| `vo_player_makeme.ogg` | `voMakeMeSound` (`sounddef.mdl:583`) | "Make me commander." | `quickchat.mdl:283` | text from data |
| `vo_player_meetatjump.ogg` | `voMeetAtJumpSound` (`sounddef.mdl:424`) | "Goto aleph"<br>"Meet you at the jump point" | `quickchat.mdl:91`<br>`quickchat.mdl:131` | text from data |
| `vo_player_minerhunt.ogg` | `voMinerHuntSound` (`sounddef.mdl:557`) | "Go miner hunting." | `quickchat.mdl:258` | text from data |
| `vo_player_minersaredead.ogg` | `voMinersAreDeadSound` (`sounddef.mdl:447`) | "Our miners are dead" | `quickchat.mdl:181` | text from data |
| `vo_player_minershammered.ogg` | `voMinersHammeredSound` (`sounddef.mdl:555`) | "Defend our miners.  They are getting hammered." | `quickchat.mdl:256` | text from data |
| `vo_player_misc17.ogg` | `voMisc17` (`sounddef.mdl:622`) | "It's all good." | `quickchat.mdl:322` | text from data |
| `vo_player_misc2.ogg` | `voMisc2` (`sounddef.mdl:619`) | "Kiss my asteroid!" | `quickchat.mdl:319` | text from data |
| `vo_player_misc20.ogg` | `voMisc20` (`sounddef.mdl:623`) | "Death row, fool." | `quickchat.mdl:323` | text from data |
| `vo_player_misc21.ogg` | `voMisc21` (`sounddef.mdl:624`) | "How ya like me now?" | `quickchat.mdl:324` | text from data |
| `vo_player_misc25.ogg` | `voMisc25` (`sounddef.mdl:625`) | "Ya'll come back now, ya hear?" | `quickchat.mdl:325` | text from data |
| `vo_player_misc27.ogg` | `voMisc27` (`sounddef.mdl:626`) | "That's the bomb, baby." | `quickchat.mdl:326` | text from data |
| `vo_player_misc3.ogg` | `voMisc3` (`sounddef.mdl:620`) | "Danger." | `quickchat.mdl:320` | text from data |
| `vo_player_misc9.ogg` | `voMisc9` (`sounddef.mdl:621`) | "Givin' it all she's got." | `quickchat.mdl:321` | text from data |
| `vo_player_needammo.ogg` | `voNeedAmmoSound` (`sounddef.mdl:493`) | "Need Ammo" | `quickchat.mdl:149` | text from data |
| `vo_player_needbase.ogg` | `voNeedBaseSound` (`sounddef.mdl:513`) | "Need base." | `quickchat.mdl:214` | text from data |
| `vo_player_needbetterfighters.ogg` | `voNeedBetterFightersSound` (`sounddef.mdl:520`) | "Need better fighters." | `quickchat.mdl:221` | text from data |
| `vo_player_needbetterwep.ogg` | `voNeedBetterWepSound` (`sounddef.mdl:549`) | "Need better weapons." | `quickchat.mdl:250` | text from data |
| `vo_player_needbomber.ogg` | `voNeedBomberSound` (`sounddef.mdl:497`) | "Need bombers." | `quickchat.mdl:160` | text from data |
| `vo_player_needcapital.ogg` | `voNeedCapitalSound` (`sounddef.mdl:529`) | "Need capital ship." | `quickchat.mdl:230` | text from data |
| `vo_player_needconstructor.ogg` | `voNeedConstructorSound` (`sounddef.mdl:516`) | "Need constructor." | `quickchat.mdl:217` | text from data |
| `vo_player_needcruiser.ogg` | `voNeedCruiserSound` (`sounddef.mdl:498`) | "Need Cruiser support" | `quickchat.mdl:151` | text from data |
| `vo_player_needdefender.ogg` | `voNeedDefenderSound` (`sounddef.mdl:519`) | "Need defenders." | `quickchat.mdl:220` | text from data |
| `vo_player_needfighter.ogg` | `voNeedFighterSound` (`sounddef.mdl:499`) | "Need fighters." | `quickchat.mdl:154` | text from data |
| `vo_player_needfightersupport.ogg` | `voNeedFighterSupportSound` (`sounddef.mdl:610`) | "Need fighter support." | `quickchat.mdl:309` | text from data |
| `vo_player_needfuel.ogg` | `voNeedFuelSound` (`sounddef.mdl:490`) | "Need fuel." | `quickchat.mdl:153` | text from data |
| `vo_player_needhelp.ogg` | `voNeedHelpSound` (`sounddef.mdl:491`) | "I need help!" | `quickchat.mdl:102` | text from data |
| `vo_player_needinterceptor.ogg` | `voNeedInterceptorSound` (`sounddef.mdl:525`) | "Need Interceptors." | `quickchat.mdl:226` | text from data |
| `vo_player_needminer.ogg` | `voNeedMinerSound` (`sounddef.mdl:532`) | "Need miners." | `quickchat.mdl:233` | text from data |
| `vo_player_needmoney.ogg` | `voNeedMoneySound` (`sounddef.mdl:550`) | "Need money." | `quickchat.mdl:251` | text from data |
| `vo_player_needobjective.ogg` | `voNeedObjectiveSound` (`sounddef.mdl:526`) | "Need objective." | `quickchat.mdl:227` | text from data |
| `vo_player_needpickup.ogg` | `voNeedPickupSound` (`sounddef.mdl:503`) | "I need a pick up... Help" | `quickchat.mdl:112` | text from data |
| `vo_player_needrepairs.ogg` | `voNeedRepairsSound` (`sounddef.mdl:492`) | "Need repairs." | `quickchat.mdl:157` | text from data |
| `vo_player_needrescue.ogg` | `voNeedRescueSound` (`sounddef.mdl:494`) | "Pickup lifepod"<br>"I need rescue. Help!" | `quickchat.mdl:94`<br>`quickchat.mdl:156` | text from data |
| `vo_player_needripcord.ogg` | `voNeedRipcordSound` (`sounddef.mdl:537`) | "Need ripcord (teleport)." | `quickchat.mdl:238` | text from data |
| `vo_player_needscout.ogg` | `voNeedScoutSound` (`sounddef.mdl:500`) | "Need scouts." | `quickchat.mdl:158` | text from data |
| `vo_player_needstealth.ogg` | `voNeedStealthSound` (`sounddef.mdl:540`) | "Need Stealths." | `quickchat.mdl:241` | text from data |
| `vo_player_needtower.ogg` | `voNeedTowerSound` (`sounddef.mdl:548`) | "Need towers." | `quickchat.mdl:249` | text from data |
| `vo_player_needtransport.ogg` | `voNeedTransportSound` (`sounddef.mdl:543`) | "Need transport." | `quickchat.mdl:244` | text from data |
| `vo_player_needturret.ogg` | `voNeedTurretSound` (`sounddef.mdl:508`) | "I need turret gunners NOW!" | `quickchat.mdl:210` | text from data |
| `vo_player_negative.ogg` | `voNegativeSound` (`sounddef.mdl:465`) | "Negative!" | `quickchat.mdl:107` | text from data |
| `vo_player_niceweather.ogg` | `voNiceWeatherSound` (`sounddef.mdl:591`) | "So, nice weather..how's the youngens? Let's play this thing!" | `quickchat.mdl:291` | text from data |
| `vo_player_nicework.ogg` | `voNiceWorkSound` (`sounddef.mdl:392`) | "Nice work." | `quickchat.mdl:145` | text from data |
| `vo_player_nomoney.ogg` | `voNoMoneySound` (`sounddef.mdl:570`) | "I don't have enough money." | `quickchat.mdl:270` | text from data |
| `vo_player_nooo.ogg` | `voNoooSound` (`sounddef.mdl:393`) | "Nooooo!" | `quickchat.mdl:141` | text from data |
| `vo_player_objectivecomplete.ogg` | `voObjectiveCompleteSound` (`sounddef.mdl:466`) | "Objective Complete." | `quickchat.mdl:108` | text from data |
| `vo_player_ohyeah.ogg` | `voOhYeahSound` (`sounddef.mdl:394`) | "Ahhh Yeah!" | `quickchat.mdl:147` | text from data |
| `vo_player_onmyway.ogg` | `voOnMyWaySound` (`sounddef.mdl:467`) | "On my way." | `quickchat.mdl:168` | text from data |
| `vo_player_ooohsorry.ogg` | `voOoohSorrySound` (`sounddef.mdl:577`) | "Oooh ... sorry about that one." | `quickchat.mdl:277` | text from data |
| `vo_player_ooooaaaa.ogg` | `voOoooAaaa` (`sounddef.mdl:627`) | "Ooooaaaah!" | `quickchat.mdl:327` | text from data |
| `vo_player_oops.ogg` | `voOopsSound` (`sounddef.mdl:510`) | "Oops, wrong voice chat...." | `quickchat.mdl:212` | text from data |
| `vo_player_outofammohmmm.ogg` | `voOutOfAmmoSound` (`sounddef.mdl:478`) | "Out of ammo...hmmm, interesting." | `quickchat.mdl:194` | text from data |
| `vo_player_payloaddelivered.ogg` | `voPayloadDeliveredSound` (`sounddef.mdl:471`) | "Payload delivered!" | `quickchat.mdl:202` | text from data |
| `vo_player_pheww.ogg` | `voPhewSound` (`sounddef.mdl:395`) | "Phewwww." | `quickchat.mdl:142` | text from data |
| `vo_player_pitstop.ogg` | `voPitstopSound` (`sounddef.mdl:596`) | "Gotta take a pit stop ... hold up." | `quickchat.mdl:296` | text from data |
| `vo_player_pursuingelectron.ogg` | `voPursuingElectronicsSound` (`sounddef.mdl:449`) | "They are pursuing Electronics" | `quickchat.mdl:180` | text from data |
| `vo_player_pursuingenergy.ogg` | `voPursuingEnergySound` (`sounddef.mdl:450`) | "They are pursuing Energy" | `quickchat.mdl:191` | text from data |
| `vo_player_pursuingordinance.ogg` | `voPursuingOrdinanceSound` (`sounddef.mdl:451`) | "They are pursuing Ordinance" | `quickchat.mdl:182` | text from data |
| `vo_player_readchat.ogg` | `voReadTheChat` (`sounddef.mdl:636`) | "Read the chat!" | `quickchat.mdl:338` | text from data |
| `vo_player_reallife.ogg` | `voRealLifeSound` (`sounddef.mdl:582`) | "Real life wants me." | `quickchat.mdl:282` | text from data |
| `vo_player_regroup.ogg` | `voRegroupSound` (`sounddef.mdl:425`) | "Regroup" | `quickchat.mdl:120` | text from data |
| `vo_player_rematch.ogg` | `voRematchSound` (`sounddef.mdl:597`) | "Great game.  How about a rematch?" | `quickchat.mdl:297` | text from data |
| `vo_player_repairstation.ogg` | `voRepairStationSound` (`sounddef.mdl:565`) | "Repair the station." | `quickchat.mdl:266` | text from data |
| `vo_player_retreat.ogg` | `voRetreatSound` (`sounddef.mdl:426`) | "Retreat!" | `quickchat.mdl:127` | text from data |
| `vo_player_ripcordhome.ogg` | `voRipcordHomeSound` (`sounddef.mdl:559`) | "Ripcord home." | `quickchat.mdl:260` | text from data |
| `vo_player_ripcording.ogg` | `voRipcordingSound` (`sounddef.mdl:396`) | "Ripcording!" | `quickchat.mdl:143` | text from data |
| `vo_player_ripcordlastresort.ogg` | `voRipcordLastResortSound` (`sounddef.mdl:479`) | "Ripcord... Last resort for the desperate." | `quickchat.mdl:203` | text from data |
| `vo_player_roger.ogg` | `voRoger` (`sounddef.mdl:637`) | "Roger." | `quickchat.mdl:339` | text from data |
| `vo_player_savingup.ogg` | `voSavingUpSound` (`sounddef.mdl:586`) | "What are you saving up for?" | `quickchat.mdl:286` | text from data |
| `vo_player_scoutaleph.ogg` | `voScoutAlephSound` (`sounddef.mdl:552`) | "We need a scout to find the alephs." | `quickchat.mdl:253` | text from data |
| `vo_player_scuseme.ogg` | `voScuseMe` (`sounddef.mdl:629`) | "Scuse me?" | `quickchat.mdl:329` | text from data |
| `vo_player_shallwebegin.ogg` | `voShallWeBeginSound` (`sounddef.mdl:600`) | "Shall we begin?" | `quickchat.mdl:300` | text from data |
| `vo_player_shieldsaredown.ogg` | `voShieldsAreDownSound` (`sounddef.mdl:448`) | "Their shields are down" | `quickchat.mdl:172` | text from data |
| `vo_player_shoot.ogg` | `voShootSound` (`sounddef.mdl:506`) | "Shhhooot!" | `quickchat.mdl:208` | text from data |
| `vo_player_shootcommander.ogg` | `voShootCommanderSound` (`sounddef.mdl:579`) | "Someone shoot the commander." | `quickchat.mdl:279` | text from data |
| `vo_player_shootingfish.ogg` | `voShootingFishSound` (`sounddef.mdl:475`) | "Easier than shooting fish in a barrel." | `quickchat.mdl:197` | text from data |
| `vo_player_slapinvestor.ogg` | `voSlapInvestorSound` (`sounddef.mdl:576`) | "Someone slap the investor!" | `quickchat.mdl:276` | text from data |
| `vo_player_startthegame.ogg` | `voStartTheGameSound` (`sounddef.mdl:587`) | "Start the game already?" | `quickchat.mdl:287` | text from data |
| `vo_player_stationrepair.ogg` | `voStationNeedsRepairsSound` (`sounddef.mdl:501`) | "Our station needs repairs" | `quickchat.mdl:150` | text from data |
| `vo_player_stayontarget.ogg` | `voStayOnTargetSound` (`sounddef.mdl:427`) | "Stay on target." | `quickchat.mdl:129` | text from data |
| `vo_player_staytogether.ogg` | `voStayTogetherSound` (`sounddef.mdl:558`) | "Stay together." | `quickchat.mdl:259` | text from data |
| `vo_player_steadytiger.ogg` | `voSteadyTigerSound` (`sounddef.mdl:581`) | "Steady tiger." | `quickchat.mdl:281` | text from data |
| `vo_player_surelyjoking.ogg` | `voSurelyJokingSound` (`sounddef.mdl:571`) | "Surely you're joking." | `quickchat.mdl:271` | text from data |
| `vo_player_sweet.ogg` | `voSweetSound` (`sounddef.mdl:397`) | "Sweet!" | `quickchat.mdl:144` | text from data |
| `vo_player_takingittothem.ogg` | `voTakingItToThemSound` (`sounddef.mdl:489`) | "Taking it to them..." | `quickchat.mdl:159` | text from data |
| `vo_player_targetneeded.ogg` | `voTargetNeededSound` (`sounddef.mdl:502`) | "Target needed" | `quickchat.mdl:111` | text from data |
| `vo_player_thanks.ogg` | `voThanksSound` (`sounddef.mdl:480`) | "Thanks" | `quickchat.mdl:110` | text from data |
| `vo_player_thankslift.ogg` | `voThanksLiftSound` (`sounddef.mdl:611`) | "Thanks for the lift!" | `quickchat.mdl:310` | text from data |
| `vo_player_thathurt.ogg` | `voThatHurtSound` (`sounddef.mdl:575`) | "Oooh ... looked like that hurt!" | `quickchat.mdl:275` | text from data |
| `vo_player_traitor.ogg` | `voTraitorSound` (`sounddef.mdl:454`) | "We have a traitor in our midst" | `quickchat.mdl:179` | text from data |
| `vo_player_transportoutbound.ogg` | `voTransportOutboundSound` (`sounddef.mdl:504`) | "Transport outbound - need escort" | `quickchat.mdl:152` | text from data |
| `vo_player_turretsattack.ogg` | `voTurretsAttackSound` (`sounddef.mdl:607`) | "Turrets, attack my target!" | `quickchat.mdl:307` | text from data |
| `vo_player_udiedwithdignity.ogg` | `voYouDiedWithDignitySound` (`sounddef.mdl:482`) | "You died with dignity." | `quickchat.mdl:205` | text from data |
| `vo_player_uhavenohonor.ogg` | `voYouHaveNoHonorSound` (`sounddef.mdl:483`) | "You have no honor." | `quickchat.mdl:200` | text from data |
| `vo_player_ullbesorry.ogg` | `voYoullBeSorrySound` (`sounddef.mdl:484`) | "You'll be sorry you did that" | `quickchat.mdl:204` | text from data |
| `vo_player_urgoodbut.ogg` | `voYouAreGoodButSound` (`sounddef.mdl:485`) | "You're good but not that good" | `quickchat.mdl:199` | text from data |
| `vo_player_wait4signal.ogg` | `voWaitForSignalSound` (`sounddef.mdl:428`) | "Wait for signal." | `quickchat.mdl:130` | text from data |
| `vo_player_wantapiece.ogg` | `voWantAPieceSound` (`sounddef.mdl:578`) | "You want a piece of me?" | `quickchat.mdl:278` | text from data |
| `vo_player_watchfire.ogg` | `voWatchFireSound` (`sounddef.mdl:398`) | "Watch your fire." | `quickchat.mdl:146` | text from data |
| `vo_player_what.ogg` | `voWhat` (`sounddef.mdl:630`) | "What?!" | `quickchat.mdl:330` | text from data |
| `vo_player_whatnow.ogg` | `voWhatNow` (`sounddef.mdl:631`) | "What, now?" | `quickchat.mdl:331` | text from data |
| `vo_player_whocommander.ogg` | `voWhoCommanderSound` (`sounddef.mdl:592`) | "Who wants to be commander?" | `quickchat.mdl:292` | text from data |
| `vo_player_yeeehaa.ogg` | `voYeeHaSound` (`sounddef.mdl:399`) | "Yee-haaaaaw!" | `quickchat.mdl:138` | text from data |
| `vo_player_yes.ogg` | `voYesSound` (`sounddef.mdl:481`) | "Yessssss!" | `quickchat.mdl:206` | text from data |
| `vo_player_yourecrazy.ogg` | `voYoureCrazySound` (`sounddef.mdl:574`) | "You're crazy!" | `quickchat.mdl:274` | text from data |
| `vo_player_yourmad.ogg` | `voYoureMadSound` (`sounddef.mdl:468`) | "You're mad" | `quickchat.mdl:166` | text from data |
| `vo_player_yowie.ogg` | `voYowieSound` (`sounddef.mdl:604`) | "Oh yeah! Yeah!" | `quickchat.mdl:304` | text from data |

### Community quick-chat pack (69 files; 69 text from data, 0 needs listening)

MA/Papsmear community sound pack (`vo_ma_*`; see `quickchat.mdl:349`). Text is the native `SonicChatVoice` caption.

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_ma_alephmineddroned.ogg` | `voalephmineddroned` (`sounddef.mdl:658`) | "The aleph is mined and droned!" | `quickchat.mdl:350` | text from data |
| `vo_ma_asseskicked.ogg` | `voasseskicked` (`sounddef.mdl:659`) | "Hey maybe you haven't been keeping up on current events: we just got our asses kicked pal!" | `quickchat.mdl:351` | text from data |
| `vo_ma_attackminefield.ogg` | `voattackminefield` (`sounddef.mdl:660`) | "Attack minefield!" | `quickchat.mdl:352` | text from data |
| `vo_ma_attacknanite.ogg` | `voattacknanite` (`sounddef.mdl:661`) | "Attack nanites!" | `quickchat.mdl:353` | text from data |
| `vo_ma_attackprobe.ogg` | `voattackprobe` (`sounddef.mdl:662`) | "Attack their probes!" | `quickchat.mdl:354` | text from data |
| `vo_ma_attackrescue.ogg` | `voattackrescue` (`sounddef.mdl:663`) | "Attack rescue probe!" | `quickchat.mdl:355` | text from data |
| `vo_ma_attackspecial.ogg` | `voattackspecial` (`sounddef.mdl:664`) | "Attack special mines!" | `quickchat.mdl:356` | text from data |
| `vo_ma_bugout.ogg` | `vobugout` (`sounddef.mdl:665`) | "Let's just bug out and call it even, ok?" | `quickchat.mdl:357` | text from data |
| `vo_ma_campaleph.ogg` | `vocampaleph` (`sounddef.mdl:666`) | "Camp the aleph!" | `quickchat.mdl:358` | text from data |
| `vo_ma_campbase.ogg` | `vocampbase` (`sounddef.mdl:667`) | "Camp their base!" | `quickchat.mdl:359` | text from data |
| `vo_ma_campteleport.ogg` | `vocampteleport` (`sounddef.mdl:668`) | "Camp their teleport!" | `quickchat.mdl:360` | text from data |
| `vo_ma_cantpodded.ogg` | `vocantpodded` (`sounddef.mdl:669`) | "I'd love to, but I'm podded." | `quickchat.mdl:361` | text from data |
| `vo_ma_capturingbase.ogg` | `vocapturingbase` (`sounddef.mdl:670`) | "Capturing base, get ready to launch!" | `quickchat.mdl:362` | text from data |
| `vo_ma_cloaked.ogg` | `vocloaked` (`sounddef.mdl:671`) | "He cloaked!" | `quickchat.mdl:363` | text from data |
| `vo_ma_defendersclose.ogg` | `vodefendersclose` (`sounddef.mdl:672`) | "Defenders, stay close to base!" | `quickchat.mdl:364` | text from data |
| `vo_ma_defendspecial.ogg` | `vodefendspecial` (`sounddef.mdl:673`) | "Defend special mines!" | `quickchat.mdl:365` | text from data |
| `vo_ma_deployrescue.ogg` | `vodeployrescue` (`sounddef.mdl:674`) | "Don't forget to take along your rescue probes!" | `quickchat.mdl:366` | text from data |
| `vo_ma_dogmeat.ogg` | `vodogmeat` (`sounddef.mdl:675`) | "You're dogmeat pal!" | `quickchat.mdl:367` | text from data |
| `vo_ma_dontdefend.ogg` | `vodontdefend` (`sounddef.mdl:676`) | "Don't defend, it's dead." | `quickchat.mdl:368` | text from data |
| `vo_ma_dontkillpods.ogg` | `vodontkillpods` (`sounddef.mdl:677`) | "Don't kill pods!" | `quickchat.mdl:369` | text from data |
| `vo_ma_dontthinkso.ogg` | `vodontthinkso` (`sounddef.mdl:678`) | "I dont think so!" | `quickchat.mdl:370` | text from data |
| `vo_ma_evenup.ogg` | `voevenup` (`sounddef.mdl:679`) | "Even up, or I'll even it up." | `quickchat.mdl:371` | text from data |
| `vo_ma_findass.ogg` | `vofindass` (`sounddef.mdl:680`) | "Find their assault ship!" | `quickchat.mdl:372` | text from data |
| `vo_ma_findcash.ogg` | `vofindcash` (`sounddef.mdl:681`) | "Find cash." | `quickchat.mdl:373` | text from data |
| `vo_ma_findconst.ogg` | `vofindconst` (`sounddef.mdl:682`) | "Find their constructors." | `quickchat.mdl:374` | text from data |
| `vo_ma_findscout.ogg` | `vofindscout` (`sounddef.mdl:683`) | "Find enemy scout." | `quickchat.mdl:375` | text from data |
| `vo_ma_gameover.ogg` | `vogameover` (`sounddef.mdl:684`) | "That's it man...Game over man, game over!" | `quickchat.mdl:376` | text from data |
| `vo_ma_gametime.ogg` | `vogametime` (`sounddef.mdl:685`) | "It's gametime." | `quickchat.mdl:377` | text from data |
| `vo_ma_harshlanguage.ogg` | `voharshlanguage` (`sounddef.mdl:686`) | "What the hell are we supposed to use man, harsh language?" | `quickchat.mdl:378` | text from data |
| `vo_ma_hello.ogg` | `vohello` (`sounddef.mdl:687`) | "Hello?" | `quickchat.mdl:379` | text from data |
| `vo_ma_howfar.ogg` | `vohowfar` (`sounddef.mdl:688`) | "How far is their base from the aleph?" | `quickchat.mdl:380` | text from data |
| `vo_ma_iqs.ogg` | `voiqs` (`sounddef.mdl:689`) | "Did IQs just drop sharply while I was away?" | `quickchat.mdl:381` | text from data |
| `vo_ma_isalephmined.ogg` | `voisalephmined` (`sounddef.mdl:690`) | "Is the aleph mined?" | `quickchat.mdl:382` | text from data |
| `vo_ma_leavemark.ogg` | `voleavemark` (`sounddef.mdl:724`) | "Ow, that's gonna leave a mark!" | `quickchat.mdl:415` | text from data |
| `vo_ma_letsgo.ogg` | `voletsgo` (`sounddef.mdl:691`) | "Let's go people, they ain't paying us by the hour..." | `quickchat.mdl:383` | text from data |
| `vo_ma_mutiny.ogg` | `vomutiny` (`sounddef.mdl:692`) | "We have a clueless commander...mutiny!" | `quickchat.mdl:384` | text from data |
| `vo_ma_naniteslaunch.ogg` | `vonaniteslaunch` (`sounddef.mdl:694`) | "Nanites, launch and wait for bomber." | `quickchat.mdl:385` | text from data |
| `vo_ma_nanitesrip.ogg` | `vonanitesrip` (`sounddef.mdl:695`) | "Nanites, ripcord in!" | `quickchat.mdl:386` | text from data |
| `vo_ma_needdefense.ogg` | `voneeddefense` (`sounddef.mdl:696`) | "Need more help on defense!" | `quickchat.mdl:387` | text from data |
| `vo_ma_needmines.ogg` | `voneedmines` (`sounddef.mdl:697`) | "Need some mines." | `quickchat.mdl:388` | text from data |
| `vo_ma_neednanonconst.ogg` | `voneednanonconst` (`sounddef.mdl:698`) | "Need nanites on the constructor!" | `quickchat.mdl:389` | text from data |
| `vo_ma_needoffense.ogg` | `voneedoffense` (`sounddef.mdl:699`) | "Need more pilots on offense!" | `quickchat.mdl:390` | text from data |
| `vo_ma_needrescue.ogg` | `voneedrescue` (`sounddef.mdl:700`) | "Need rescue probe!" | `quickchat.mdl:391` | text from data |
| `vo_ma_needtpscout.ogg` | `voneedtpscout` (`sounddef.mdl:701`) | "Need a teleport scout!" | `quickchat.mdl:392` | text from data |
| `vo_ma_noImeanit.ogg` | `vonoImeanit` (`sounddef.mdl:702`) | "I said no, and I mean it!" | `quickchat.mdl:393` | text from data |
| `vo_ma_notenough.ogg` | `vonotenough` (`sounddef.mdl:703`) | "They ain't paying us enough for this man..." | `quickchat.mdl:394` | text from data |
| `vo_ma_notime.ogg` | `vonotime` (`sounddef.mdl:704`) | "Look, I don't have time for this." | `quickchat.mdl:395` | text from data |
| `vo_ma_notseen.ogg` | `vonotseen` (`sounddef.mdl:705`) | "They don't see me." | `quickchat.mdl:396` | text from data |
| `vo_ma_nowyouseeme.ogg` | `vonowyouseeme` (`sounddef.mdl:706`) | "Now you see me, now you don't." | `quickchat.mdl:397` | text from data |
| `vo_ma_offturret.ogg` | `vooffturret` (`sounddef.mdl:707`) | "Get off my turrets man!" | `quickchat.mdl:398` | text from data |
| `vo_ma_pickteams.ogg` | `vopickteams` (`sounddef.mdl:708`) | "Can we pick teams?" | `quickchat.mdl:399` | text from data |
| `vo_ma_pickuppods.ogg` | `vopickuppods` (`sounddef.mdl:709`) | "We need someone to pickup pods." | `quickchat.mdl:400` | text from data |
| `vo_ma_pickuptech.ogg` | `vopickuptech` (`sounddef.mdl:728`) | "Pickup tech!" | `quickchat.mdl:93` | text from data |
| `vo_ma_podded.ogg` | `vopodded` (`sounddef.mdl:725`) | "Damn! I got podded." | `quickchat.mdl:416` | text from data |
| `vo_ma_pushop.ogg` | `vopushop` (`sounddef.mdl:710`) | "They're pushing their op con!" | `quickchat.mdl:401` | text from data |
| `vo_ma_ready.ogg` | `voready` (`sounddef.mdl:711`) | "Ready." | `quickchat.mdl:402` | text from data |
| `vo_ma_ripped.ogg` | `voripped` (`sounddef.mdl:712`) | "He ripped!" | `quickchat.mdl:403` | text from data |
| `vo_ma_rush.ogg` | `vorush` (`sounddef.mdl:713`) | "Rush'em!" | `quickchat.mdl:404` | text from data |
| `vo_ma_scoutahead.ogg` | `voscoutahead` (`sounddef.mdl:714`) | "Scout ahead for threats!" | `quickchat.mdl:405` | text from data |
| `vo_ma_settingssuck.ogg` | `vosettingssuck` (`sounddef.mdl:715`) | "Settings suck!" | `quickchat.mdl:406` | text from data |
| `vo_ma_spotted.ogg` | `vospotted` (`sounddef.mdl:716`) | "Oh they see me..I've been spotted." | `quickchat.mdl:407` | text from data |
| `vo_ma_stayoutofmiddle.ogg` | `vostayoutofmiddle` (`sounddef.mdl:717`) | "Stay out of the middle aleph!" | `quickchat.mdl:408` | text from data |
| `vo_ma_stopgrin.ogg` | `vostopgrin` (`sounddef.mdl:718`) | "Stop your grinnin' and drop your linen." | `quickchat.mdl:409` | text from data |
| `vo_ma_stopspam.ogg` | `vostopspam` (`sounddef.mdl:726`) | "Please stop spamming." | `quickchat.mdl:417` | text from data |
| `vo_ma_theyexp.ogg` | `votheyexp` (`sounddef.mdl:719`) | "They are pursuing expansion." | `quickchat.mdl:410` | text from data |
| `vo_ma_theysup.ogg` | `votheysup` (`sounddef.mdl:720`) | "They are pursuing supremacy." | `quickchat.mdl:411` | text from data |
| `vo_ma_theytac.ogg` | `votheytac` (`sounddef.mdl:721`) | "They are pursuing tactical." | `quickchat.mdl:412` | text from data |
| `vo_ma_wakeup.ogg` | `vowakeup` (`sounddef.mdl:727`) | "Yo! Wake up! You there?" | `quickchat.mdl:418` | text from data |
| `vo_ma_wonttolerate.ogg` | `vowonttolerate` (`sounddef.mdl:722`) | "We will not tolerate this behavior." | `quickchat.mdl:413` | text from data |

### Announcer (SAL) (75 files; 0 text from data, 75 needs listening)

Announcer / situational-awareness lines (`vo_sal_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_sal_artifact.ogg` | `artifactFoundSound` (`sounddef.mdl:776`) | — | — | needs listening |
| `vo_sal_autopilotdisengage.ogg` | `salAutopilotDisengageSound` (`sounddef.mdl:806`) | — | — | needs listening |
| `vo_sal_autopilotengage.ogg` | `salAutopilotEngageSound` (`sounddef.mdl:805`) | — | — | needs listening |
| `vo_sal_bombersighted.ogg` | `bomberDetectedSound` (`sounddef.mdl:761`) | — | — | needs listening |
| `vo_sal_booted.ogg` | `salBootedSound` (`sounddef.mdl:828`) | — | — | needs listening |
| `vo_sal_boundryexceeded.ogg` | `salBoundryExceededSound` (`sounddef.mdl:803`) | — | — | needs listening |
| `vo_sal_capitalsighted.ogg` | `capitalDetectedSound` (`sounddef.mdl:763`) | — | — | needs listening |
| `vo_sal_cargofull.ogg` | `salCargoFullSound` (`sounddef.mdl:810`) | — | — | needs listening |
| `vo_sal_carrieratrisk.ogg` | `carrierThreatenedSound` (`sounddef.mdl:760`) | — | — | needs listening |
| `vo_sal_carrierattack.ogg` | `carrierUnderAttackSound` (`sounddef.mdl:750`) | — | — | needs listening |
| `vo_sal_carrierdetected.ogg` | `carrierDetectedSound` (`sounddef.mdl:762`) | — | — | needs listening |
| `vo_sal_chaffdepleted.ogg` | `salChaffDepletedSound` (`sounddef.mdl:820`) | — | — | needs listening |
| `vo_sal_clearedwall.ogg` | `salClearedShieldWallSound` (`sounddef.mdl:800`) | — | — | needs listening |
| `vo_sal_cloakdisengage.ogg` | `salCloakDisengageSound` (`sounddef.mdl:808`) | — | — | needs listening |
| `vo_sal_cloakengage.ogg` | `salCloakEngageSound` (`sounddef.mdl:807`) | — | — | needs listening |
| `vo_sal_commencescan.ogg` | `salCommenceScanSound` (`sounddef.mdl:785`) | — | — | needs listening |
| `vo_sal_completeddev.ogg` | `salCompletedEquipmentSound` (`sounddef.mdl:796`) | — | — | needs listening |
| `vo_sal_completeddramatic.ogg` | `salCompletedDramaticSound` (`sounddef.mdl:797`) | — | — | needs listening |
| `vo_sal_completedfabrication.ogg` | `salCompletedShipSound` (`sounddef.mdl:794`) | — | — | needs listening |
| `vo_sal_completedmod.ogg` | `salCompletedModsSound` (`sounddef.mdl:795`) | — | — | needs listening |
| `vo_sal_completedradical.ogg` | `salCompletedRadicalSound` (`sounddef.mdl:798`) | — | — | needs listening |
| `vo_sal_contactsinrange.ogg` | `salContactsInRangeSound` (`sounddef.mdl:789`) | — | — | needs listening |
| `vo_sal_coremeltdown.ogg` | `salCoreMeltdownSound` (`sounddef.mdl:793`) | — | — | needs listening |
| `vo_sal_crimsonsighted.ogg` | `salCrimsonSightedSound` (`sounddef.mdl:787`) | — | — | needs listening |
| `vo_sal_dispenserempty.ogg` | `salDispenserEmptySound` (`sounddef.mdl:822`) | — | — | needs listening |
| `vo_sal_enemyjoiners.ogg` | `salEnemyJoinersSound` (`sounddef.mdl:830`) | — | — | needs listening |
| `vo_sal_enemyleaves.ogg` | `salEnemyLeavesSound` (`sounddef.mdl:831`) | — | — | needs listening |
| `vo_sal_enemytroops.ogg` | `salEnemyTroopsSound` (`sounddef.mdl:792`) | — | — | needs listening |
| `vo_sal_enteredwall.ogg` | `salEnteredShieldWallSound` (`sounddef.mdl:799`) | — | — | needs listening |
| `vo_sal_hullcritical.ogg` | `hullLowSound` (`sounddef.mdl:374`) | — | — | needs listening |
| `vo_sal_ironsighted.ogg` | `salIronSightedSound` (`sounddef.mdl:788`) | — | — | needs listening |
| `vo_sal_lowenergy.ogg` | `energyLowSound` (`sounddef.mdl:373`) | — | — | needs listening |
| `vo_sal_madecommander.ogg` | `commanderSound` (`sounddef.mdl:779`) | — | — | needs listening |
| `vo_sal_madeinvestor.ogg` | `investorSound` (`sounddef.mdl:780`) | — | — | needs listening |
| `vo_sal_mia.ogg` | `salMIASound` (`sounddef.mdl:826`)<br>`salQuitSound` (`sounddef.mdl:827`) | — | — | needs listening |
| `vo_sal_minercritical.ogg` | `minerCriticalSound` (`sounddef.mdl:749`) | — | — | needs listening |
| `vo_sal_minerpartial.ogg` | `droneComingHomeEmptySound` (`sounddef.mdl:738`) | — | — | needs listening |
| `vo_sal_missilesdepleted.ogg` | `salMissilesDepletedSound` (`sounddef.mdl:821`) | — | — | needs listening |
| `vo_sal_missiletech.ogg` | `newMissilesCompletedSound` (`sounddef.mdl:1290`) | — | — | needs listening |
| `vo_sal_mustbeatstation.ogg` | `salMustBeAtStationSound` (`sounddef.mdl:813`) | — | — | needs listening |
| `vo_sal_newequip.ogg` | `newEquipmentCompletedSound` (`sounddef.mdl:1291`) | — | — | needs listening |
| `vo_sal_noammo.ogg` | `salNoAmmoSound` (`sounddef.mdl:812`) | — | — | needs listening |
| `vo_sal_nofuel.ogg` | `salNoFuelSound` (`sounddef.mdl:811`) | — | — | needs listening |
| `vo_sal_noripcord.ogg` | `salNoRipcordSound` (`sounddef.mdl:348`)<br>`salRipcordDestroyedSound` (`sounddef.mdl:349`) | — | — | needs listening |
| `vo_sal_noturrets.ogg` | `noTurretsSound` (`sounddef.mdl:783`) | — | — | needs listening |
| `vo_sal_playerboarded.ogg` | `boardSound` (`sounddef.mdl:782`) | — | — | needs listening |
| `vo_sal_playerwaiting.ogg` | `salPlayerWaitingSound` (`sounddef.mdl:824`) | — | — | needs listening |
| `vo_sal_quit.ogg` | — (no `sounddef.mdl` entry) | — | — | needs listening |
| `vo_sal_recruitsarrived.ogg` | `salRecruitsArrivedSound` (`sounddef.mdl:825`) | — | — | needs listening |
| `vo_sal_redalert.ogg` | `salRedAlertSound` (`sounddef.mdl:790`) | — | — | needs listening |
| `vo_sal_reloading.ogg` | `salReloadingSound` (`sounddef.mdl:819`) | — | — | needs listening |
| `vo_sal_reloadingammo.ogg` | `salReloadingAmmoSound` (`sounddef.mdl:818`) | — | — | needs listening |
| `vo_sal_reloadingchaff.ogg` | `salReloadingChaffSound` (`sounddef.mdl:815`) | — | — | needs listening |
| `vo_sal_reloadingdispenser.ogg` | `salReloadingDispenserSound` (`sounddef.mdl:817`) | — | — | needs listening |
| `vo_sal_reloadingfuel.ogg` | `salReloadingFuelSound` (`sounddef.mdl:814`) | — | — | needs listening |
| `vo_sal_reloadingmissiles.ogg` | `salReloadingMissilesSound` (`sounddef.mdl:816`) | — | — | needs listening |
| `vo_sal_researchcomplete.ogg` | `newResearchCompletedSound` (`sounddef.mdl:1287`) | — | — | needs listening |
| `vo_sal_ripcordaborted.ogg` | `salRipcordAbortedSound` (`sounddef.mdl:351`) | — | — | needs listening |
| `vo_sal_rixsighted.ogg` | `salRixSightedSound` (`sounddef.mdl:786`) | — | — | needs listening |
| `vo_sal_sectorcrowded.ogg` | `salSectorCrowdedSound` (`sounddef.mdl:804`) | — | — | needs listening |
| `vo_sal_sectorlost.ogg` | `sectorLostSound` (`sounddef.mdl:769`) | — | — | needs listening |
| `vo_sal_sectorsecured.ogg` | `sectorSecuredSound` (`sounddef.mdl:768`) | — | — | needs listening |
| `vo_sal_shieldsdown.ogg` | `salShieldsDownSound` (`sounddef.mdl:809`) | — | — | needs listening |
| `vo_sal_shieldsoffline.ogg` | `salShieldsOfflineSound` (`sounddef.mdl:791`) | — | — | needs listening |
| `vo_sal_shipcantripcord.ogg` | `salShipCantRipcordSound` (`sounddef.mdl:350`) | — | — | needs listening |
| `vo_sal_shipisrepaired.ogg` | `salRepairedAtCarrierSound` (`sounddef.mdl:802`) | — | — | needs listening |
| `vo_sal_shiptech.ogg` | `newShipCompletedSound` (`sounddef.mdl:1288`) | — | — | needs listening |
| `vo_sal_stationrisk.ogg` | `stationThreatenedSound` (`sounddef.mdl:766`) | — | — | needs listening |
| `vo_sal_stationupgrade.ogg` | `newStationUpgradeSound` (`sounddef.mdl:1292`) | — | — | needs listening |
| `vo_sal_teleportsighted.ogg` | `teleportDetectedSound` (`sounddef.mdl:764`) | — | — | needs listening |
| `vo_sal_traitor.ogg` | `salChangeSidesSound` (`sounddef.mdl:829`) | — | — | needs listening |
| `vo_sal_transportsighted.ogg` | `transportDetectedSound` (`sounddef.mdl:765`) | — | — | needs listening |
| `vo_sal_watchfire.ogg` | `droneWatchFireSound` (`sounddef.mdl:732`) | — | — | needs listening |
| `vo_sal_welcomehome.ogg` | `salWelcomeHomeSound` (`sounddef.mdl:801`) | — | — | needs listening |
| `vo_sal_weptech.ogg` | `newWeaponCompletedSound` (`sounddef.mdl:1289`) | — | — | needs listening |

### Station alerts — under attack (23 files; 0 text from data, 23 needs listening)

Station or builder under-attack lines (`vo_attack_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_attack_expansion.ogg` | `expansionAttackedSound` (`sounddef.mdl:1218`) | — | — | needs listening |
| `vo_attack_expansionbuilder.ogg` | `expansionBuilderAttackedSound` (`sounddef.mdl:1182`) | — | — | needs listening |
| `vo_attack_garrison.ogg` | `garrisonAttackedSound` (`sounddef.mdl:1213`) | — | — | needs listening |
| `vo_attack_garrisonbuilder.ogg` | `garrisonBuilderAttackedSound` (`sounddef.mdl:1177`) | — | — | needs listening |
| `vo_attack_mine.ogg` | `mineAttackedSound` (`sounddef.mdl:1221`) | — | — | needs listening |
| `vo_attack_minebuilder.ogg` | `mineBuilderAttackedSound` (`sounddef.mdl:1185`) | — | — | needs listening |
| `vo_attack_miner.ogg` | `minerUnderAttackSound` (`sounddef.mdl:748`) | — | — | needs listening |
| `vo_attack_outpost.ogg` | `outpostAttackedSound` (`sounddef.mdl:1214`) | — | — | needs listening |
| `vo_attack_outpostbuilder.ogg` | `outpostBuilderAttackedSound` (`sounddef.mdl:1178`) | — | — | needs listening |
| `vo_attack_palisade.ogg` | `palisadeAttackedSound` (`sounddef.mdl:1222`) | — | — | needs listening |
| `vo_attack_palisadebuilder.ogg` | `palisadeBuilderAttackedSound` (`sounddef.mdl:1186`) | — | — | needs listening |
| `vo_attack_refinery.ogg` | `refineryAttackedSound` (`sounddef.mdl:1217`) | — | — | needs listening |
| `vo_attack_refinerybuilder.ogg` | `refineryBuilderAttackedSound` (`sounddef.mdl:1181`) | — | — | needs listening |
| `vo_attack_research.ogg` | `researchAttackedSound` (`sounddef.mdl:1223`) | — | — | needs listening |
| `vo_attack_researchbuilder.ogg` | `researchBuilderAttackedSound` (`sounddef.mdl:1187`) | — | — | needs listening |
| `vo_attack_shipyard.ogg` | `shipyardAttackedSound` (`sounddef.mdl:1215`) | — | — | needs listening |
| `vo_attack_shipyardbuilder.ogg` | `shipyardBuilderAttackedSound` (`sounddef.mdl:1179`) | — | — | needs listening |
| `vo_attack_supremecy.ogg` | `supremecyAttackedSound` (`sounddef.mdl:1219`) | — | — | needs listening |
| `vo_attack_supremecybuilder.ogg` | `supremecyBuilderAttackedSound` (`sounddef.mdl:1183`) | — | — | needs listening |
| `vo_attack_tactical.ogg` | `tacticalAttackedSound` (`sounddef.mdl:1220`) | — | — | needs listening |
| `vo_attack_tacticalbuilder.ogg` | `tacticalBuilderAttackedSound` (`sounddef.mdl:1184`) | — | — | needs listening |
| `vo_attack_teleport.ogg` | `teleportAttackedSound` (`sounddef.mdl:1216`) | — | — | needs listening |
| `vo_attack_teleportbuilder.ogg` | `teleportBuilderAttackedSound` (`sounddef.mdl:1180`) | — | — | needs listening |

### Station alerts — destroyed (25 files; 0 text from data, 25 needs listening)

Station or builder destroyed lines (`vo_destroy_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_destroy_carrier.ogg` | `carrierDestroyedSound` (`sounddef.mdl:743`) | — | — | needs listening |
| `vo_destroy_enemyexpansion.ogg` | `expansionEnemyDestroyedSound` (`sounddef.mdl:1279`) | — | — | needs listening |
| `vo_destroy_enemygarrison.ogg` | `garrisonEnemyDestroyedSound` (`sounddef.mdl:1274`) | — | — | needs listening |
| `vo_destroy_enemymine.ogg` | `mineEnemyDestroyedSound` (`sounddef.mdl:1282`) | — | — | needs listening |
| `vo_destroy_enemyoutpost.ogg` | `outpostEnemyDestroyedSound` (`sounddef.mdl:1275`) | — | — | needs listening |
| `vo_destroy_enemypalisade.ogg` | `palisadeEnemyDestroyedSound` (`sounddef.mdl:1283`) | — | — | needs listening |
| `vo_destroy_enemyrefinery.ogg` | `refineryEnemyDestroyedSound` (`sounddef.mdl:1278`) | — | — | needs listening |
| `vo_destroy_enemyresearch.ogg` | `researchEnemyDestroyedSound` (`sounddef.mdl:1284`) | — | — | needs listening |
| `vo_destroy_enemyshipyard.ogg` | `shipyardEnemyDestroyedSound` (`sounddef.mdl:1276`) | — | — | needs listening |
| `vo_destroy_enemysupremecy.ogg` | `supremecyEnemyDestroyedSound` (`sounddef.mdl:1280`) | — | — | needs listening |
| `vo_destroy_enemytactical.ogg` | `tacticalEnemyDestroyedSound` (`sounddef.mdl:1281`) | — | — | needs listening |
| `vo_destroy_enemyteleport.ogg` | `teleportEnemyDestroyedSound` (`sounddef.mdl:1277`) | — | — | needs listening |
| `vo_destroy_expansion.ogg` | `expansionBuilderDestroyedSound` (`sounddef.mdl:1194`)<br>`expansionDestroyedSound` (`sounddef.mdl:1242`) | — | — | needs listening |
| `vo_destroy_garrison.ogg` | `garrisonBuilderDestroyedSound` (`sounddef.mdl:1189`)<br>`garrisonDestroyedSound` (`sounddef.mdl:1237`) | — | — | needs listening |
| `vo_destroy_mine.ogg` | `mineDestroyedSound` (`sounddef.mdl:1245`) | — | — | needs listening |
| `vo_destroy_minebuilder.ogg` | `mineBuilderDestroyedSound` (`sounddef.mdl:1197`) | — | — | needs listening |
| `vo_destroy_miner.ogg` | `minerDestroyedSound` (`sounddef.mdl:742`) | — | — | needs listening |
| `vo_destroy_outpost.ogg` | `outpostBuilderDestroyedSound` (`sounddef.mdl:1190`)<br>`outpostDestroyedSound` (`sounddef.mdl:1238`) | — | — | needs listening |
| `vo_destroy_palisade.ogg` | `palisadeBuilderDestroyedSound` (`sounddef.mdl:1198`)<br>`palisadeDestroyedSound` (`sounddef.mdl:1246`) | — | — | needs listening |
| `vo_destroy_refinery.ogg` | `refineryBuilderDestroyedSound` (`sounddef.mdl:1193`)<br>`refineryDestroyedSound` (`sounddef.mdl:1241`) | — | — | needs listening |
| `vo_destroy_research.ogg` | `researchBuilderDestroyedSound` (`sounddef.mdl:1199`)<br>`researchDestroyedSound` (`sounddef.mdl:1247`) | — | — | needs listening |
| `vo_destroy_shipyard.ogg` | `shipyardBuilderDestroyedSound` (`sounddef.mdl:1191`)<br>`shipyardDestroyedSound` (`sounddef.mdl:1239`) | — | — | needs listening |
| `vo_destroy_supremecy.ogg` | `supremecyBuilderDestroyedSound` (`sounddef.mdl:1195`)<br>`supremecyDestroyedSound` (`sounddef.mdl:1243`) | — | — | needs listening |
| `vo_destroy_tactical.ogg` | `tacticalBuilderDestroyedSound` (`sounddef.mdl:1196`)<br>`tacticalDestroyedSound` (`sounddef.mdl:1244`) | — | — | needs listening |
| `vo_destroy_teleport.ogg` | `teleportBuilderDestroyedSound` (`sounddef.mdl:1192`)<br>`teleportDestroyedSound` (`sounddef.mdl:1240`) | — | — | needs listening |

### Station alerts — captured (18 files; 0 text from data, 18 needs listening)

Station capture lines (`vo_capture_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_capture_enemyexpansion.ogg` | `expansionEnemyCapturedSound` (`sounddef.mdl:1266`) | — | — | needs listening |
| `vo_capture_enemygarrison.ogg` | `garrisonEnemyCapturedSound` (`sounddef.mdl:1261`) | — | — | needs listening |
| `vo_capture_enemymine.ogg` | `mineEnemyCapturedSound` (`sounddef.mdl:1269`) | — | — | needs listening |
| `vo_capture_enemyoutpost.ogg` | `outpostEnemyCapturedSound` (`sounddef.mdl:1262`) | — | — | needs listening |
| `vo_capture_enemypalisade.ogg` | `palisadeEnemyCapturedSound` (`sounddef.mdl:1270`) | — | — | needs listening |
| `vo_capture_enemyresearch.ogg` | `researchEnemyCapturedSound` (`sounddef.mdl:1271`) | — | — | needs listening |
| `vo_capture_enemyshipyard.ogg` | `shipyardEnemyCapturedSound` (`sounddef.mdl:1263`) | — | — | needs listening |
| `vo_capture_enemysupremecy.ogg` | `supremecyEnemyCapturedSound` (`sounddef.mdl:1267`) | — | — | needs listening |
| `vo_capture_enemytactical.ogg` | `tacticalEnemyCapturedSound` (`sounddef.mdl:1268`) | — | — | needs listening |
| `vo_capture_expansion.ogg` | `expansionCapturedSound` (`sounddef.mdl:1254`) | — | — | needs listening |
| `vo_capture_garrison.ogg` | `garrisonCapturedSound` (`sounddef.mdl:1249`) | — | — | needs listening |
| `vo_capture_mine.ogg` | `mineCapturedSound` (`sounddef.mdl:1257`) | — | — | needs listening |
| `vo_capture_outpost.ogg` | `outpostCapturedSound` (`sounddef.mdl:1250`) | — | — | needs listening |
| `vo_capture_palisade.ogg` | `palisadeCapturedSound` (`sounddef.mdl:1258`) | — | — | needs listening |
| `vo_capture_research.ogg` | `researchCapturedSound` (`sounddef.mdl:1259`) | — | — | needs listening |
| `vo_capture_shipyard.ogg` | `shipyardCapturedSound` (`sounddef.mdl:1251`) | — | — | needs listening |
| `vo_capture_supremecy.ogg` | `supremecyCapturedSound` (`sounddef.mdl:1255`) | — | — | needs listening |
| `vo_capture_tactical.ogg` | `tacticalCapturedSound` (`sounddef.mdl:1256`) | — | — | needs listening |

### Station alerts — critical (1 files; 0 text from data, 1 needs listening)

Station critical alert (`vo_critical_station`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_critical_station.ogg` | `dn_tranCritical` (`sounddef.mdl:75`)<br>`garrisonCritical` (`sounddef.mdl:1225`) | — | — | needs listening |

### Builder / constructor (17 files; 0 text from data, 17 needs listening)

Builder / constructor voice lines (`vo_builder_*`, plus `vo_cover_builder` and `vo_detect_builder`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_builder_aintgonnawork.ogg` | `droneAintGonnaWorkSound` (`sounddef.mdl:751`) | — | — | needs listening |
| `vo_builder_expansion.ogg` | `expansionCompletedSound` (`sounddef.mdl:1206`) | — | — | needs listening |
| `vo_builder_garrison.ogg` | `garrisonCompletedSound` (`sounddef.mdl:1201`) | — | — | needs listening |
| `vo_builder_mine.ogg` | `mineCompletedSound` (`sounddef.mdl:1209`) | — | — | needs listening |
| `vo_builder_nobuild.ogg` | `droneWhereToBuildSound` (`sounddef.mdl:739`) | — | — | needs listening |
| `vo_builder_outpost.ogg` | `outpostCompletedSound` (`sounddef.mdl:1202`) | — | — | needs listening |
| `vo_builder_palisade.ogg` | `palisadeCompletedSound` (`sounddef.mdl:1210`) | — | — | needs listening |
| `vo_builder_refinery.ogg` | `refineryCompletedSound` (`sounddef.mdl:1205`) | — | — | needs listening |
| `vo_builder_research.ogg` | `researchCompletedSound` (`sounddef.mdl:1211`) | — | — | needs listening |
| `vo_builder_shipyard.ogg` | `shipyardCompletedSound` (`sounddef.mdl:1203`) | — | — | needs listening |
| `vo_builder_supremecy.ogg` | `supremecyCompletedSound` (`sounddef.mdl:1207`) | — | — | needs listening |
| `vo_builder_tactical.ogg` | `tacticalCompletedSound` (`sounddef.mdl:1208`) | — | — | needs listening |
| `vo_builder_teleport.ogg` | `teleportCompletedSound` (`sounddef.mdl:1204`) | — | — | needs listening |
| `vo_builder_teleportenemy.ogg` | `teleportProbeSpottedSound` (`sounddef.mdl:756`) | — | — | needs listening |
| `vo_builder_teleportprobe.ogg` | `teleportProbeActiveSound` (`sounddef.mdl:755`) | — | — | needs listening |
| `vo_cover_builder.ogg` | `constructorRunningSound` (`sounddef.mdl:753`) | — | — | needs listening |
| `vo_detect_builder.ogg` | `constructorThreatenedSound` (`sounddef.mdl:759`) | — | — | needs listening |

### Miner (9 files; 1 text from data, 8 needs listening)

Miner voice lines (`vo_miner_*` and `vo_detect_miner`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_detect_miner.ogg` | `minerThreatenedSound` (`sounddef.mdl:758`) | — | — | needs listening |
| `vo_miner_cantdothat.ogg` | `droneCantDoThatSound` (`sounddef.mdl:734`) | — | — | needs listening |
| `vo_miner_dontgetpaid.ogg` | `droneTooMuchDamageSound` (`sounddef.mdl:735`) | — | — | needs listening |
| `vo_miner_enemyonscope.ogg` | `droneEnemyOnScopeSound` (`sounddef.mdl:731`) | — | — | needs listening |
| `vo_miner_intransit.ogg` | `droneInTransitSound` (`sounddef.mdl:746`) | — | — | needs listening |
| `vo_miner_mining.ogg` | `droneMiningSound` (`sounddef.mdl:752`) | — | — | needs listening |
| `vo_miner_report4duty.ogg` | `droneReport4DutySound` (`sounddef.mdl:730`) | "Miner reporting for duty." | `TrainingSlideData.cs:88` | text from data |
| `vo_miner_underattack.ogg` | `droneUnderAttackSound` (`sounddef.mdl:747`) | — | — | needs listening |
| `vo_miner_yougotit.ogg` | `droneYouGotItSound` (`sounddef.mdl:733`) | — | — | needs listening |

### Construction requests (9 files; 0 text from data, 9 needs listening)

Requests for build locations (`vo_request_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_request_buildercarbon.ogg` | `constructorReqCarbonSound` (`sounddef.mdl:1170`) | — | — | needs listening |
| `vo_request_buildergeneric.ogg` | `constructorReqGenericSound` (`sounddef.mdl:1171`) | — | — | needs listening |
| `vo_request_builderhelium.ogg` | `constructorReqHeliumSound` (`sounddef.mdl:1174`) | — | — | needs listening |
| `vo_request_buildersilicon.ogg` | `constructorReqSiliconSound` (`sounddef.mdl:1172`) | — | — | needs listening |
| `vo_request_builderuranium.ogg` | `constructorReqUraniumSound` (`sounddef.mdl:1173`) | — | — | needs listening |
| `vo_request_minefield.ogg` | `droneWhereToLayMinefieldSound` (`sounddef.mdl:740`) | — | — | needs listening |
| `vo_request_miner.ogg` | `droneTooCrowdedSound` (`sounddef.mdl:736`)<br>`droneWhereToSound` (`sounddef.mdl:737`) | — | — | needs listening |
| `vo_request_special.ogg` | `constructorReqSpecialSound` (`sounddef.mdl:1175`) | — | — | needs listening |
| `vo_request_tower.ogg` | `droneWhereToLayTowerSound` (`sounddef.mdl:741`) | — | — | needs listening |

### Objective status (5 files; 0 text from data, 5 needs listening)

Secured / stolen objective lines (`vo_secured_*`, `vo_stolen_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_secured_artifact.ogg` | `artifactSecuredSound` (`sounddef.mdl:777`) | — | — | needs listening |
| `vo_secured_enemyflag.ogg` | `enemyFlagSecuredSound` (`sounddef.mdl:774`) | — | — | needs listening |
| `vo_secured_flag.ogg` | `flagSecuredSound` (`sounddef.mdl:772`) | — | — | needs listening |
| `vo_stolen_enemyflag.ogg` | `enemyFlagLostSound` (`sounddef.mdl:773`) | — | — | needs listening |
| `vo_stolen_flag.ogg` | `flagLostSound` (`sounddef.mdl:771`) | — | — | needs listening |

### Match timer (5 files; 0 text from data, 5 needs listening)

Countdown / match-timer lines (`vo_time_*`).

| File | Sound id (sounddef name) | Spoken text | Source | Status |
|---|---|---|---|---|
| `vo_time_10min.ogg` | `countdown10minSound` (`sounddef.mdl:327`) | — | — | needs listening |
| `vo_time_15sec.ogg` | `countdown15Sound` (`sounddef.mdl:331`) | — | — | needs listening |
| `vo_time_1min.ogg` | `countdown1minSound` (`sounddef.mdl:329`) | — | — | needs listening |
| `vo_time_30sec.ogg` | `countdown30Sound` (`sounddef.mdl:330`) | — | — | needs listening |
| `vo_time_5min.ogg` | `countdown5minSound` (`sounddef.mdl:328`) | — | — | needs listening |
