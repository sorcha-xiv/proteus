# Body refit IPC

Another plugin can ask Proteus to refit one garment onto one body size and get the refitted model back. Proteus writes
nothing for it: no mod, no option, no setting. The caller decides where the model goes, for example a mod of its own
installed through Penumbra. The provider is `Proteus/Interop/RefitIpcProvider.cs`; the refit is
`Proteus/Services/SingleRefit.cs`.

Sorcha Refit (`SorchaRefit/`, internal name `SorchaRefit`) is this refit alone as its own plugin, which runs beside
any Proteus. It serves the same labels and versions with `SorchaRefit.` in place of `Proteus.Refit.`
(`SorchaRefit.ApiVersion` and so on), so neither shadows the other's. Sorcha calls Sorcha Refit's.

| Label | Kind | Arguments | Returns |
|---|---|---|---|
| `Proteus.Refit.ApiVersion` | Func | none | `(int Major, int Minor)`, now `(1, 47)` |
| `Proteus.Refit.ListSizes` | Func | `string bodyFolder, string slot, string race` | `List<(string Rel, string Group, string Section, string Name)>` |
| `Proteus.Refit.Start` | Func | `string requestJson` | `(int Job, string Message)` |
| `Proteus.Refit.Result` | Func | `int job` | `(string State, string Message, byte[]? Model)` |
| `Proteus.Refit.Cancel` (1.2) | Func | `int job` | `bool` |

A caller checks `Proteus.Refit.ApiVersion` first: a Proteus without these labels does not offer the refit. The minor
also rises whenever the models a refit makes change, without any change to the calls (1.4: a top's hem that cannot
tell shapes of one size apart still brings the hips; 1.5: skin pressed under the cloth it comes through; 1.6: shoes and
gloves refitted by their legs and arms; 1.7: skin pressed by the cloth faces' rims too, in rounds; 1.8: nipples pressed however proud; 1.9: skin just through a
layer pressed too, small faces included). Version 1.10 preserves cut and full torso options. Version 1.11 also keeps
paired full torsos and legs. Version 1.12 reduces folds on these shapes during larger size changes and skin
corrections. Version 1.13 presses skin around proud nipples more completely. Version 1.14 leaves the crotch of panties
on the legs as far as their author rigged it. Version 1.15 draws a nipple far prouder than the garment's body pressed
flat under the cloth instead of leaving a hole there. Version 1.16 refits a piece on an accessory slot that lies on the
skin, such as a tattoo carried by a ring. Version 1.17 presses skin standing out where coarse cloth bends over the
body, between its faces, as at a nipple under a loose dress. Version 1.18 keeps cloth panels whose edges meet without
sharing points sewn together, so their seams no longer open. Version 1.19 keeps a panel spanning the cleavage from
crumpling where the body's change folds it. Version 1.20 keeps a crotch panel rigged like the skin following the
body's middle instead of one thigh, so the skin no longer shows through it when seated. Version 1.21 keeps cloth pieces
laid exactly 1 mm apart together, such as a neckline sewn inside its neckband, so no slit of skin opens along it.
Version 1.22 keeps a finely drawn top smooth over the breasts instead of crumpled, with less skin through it there.
Version 1.23 keeps cloth from following the full stretch of a covered nipple when fitting onto a larger chest.
Version 1.24 keeps a top outside the legs worn with it, as its author had it, and draws the new body's skin where a much
rounder body left specks of it out in the open.
Version 1.25 keeps an open edge laid against its own piece with it, such as a bodice sewn behind its trim, so no slit
of skin opens beside it.
Version 1.26 leaves no gap at the waist when the new body's chest and legs meet lower than those of the body the garment
was made on, keeps a crotch panel rigged to the hips on its skin with the legs parted, and keeps the shape of a small
solid ornament, such as a heart over the nipple, that a larger breast would swallow.
Version 1.27 refits boots and gloves that carry no body skin, read by the outfit's legs or top, keeps a shoe outside
stockings that belong to those legs, and no longer lets the skin break a thin strap laid across it.
Version 1.28 keeps stockings on the leg: cloth laid on it below the crotch is no longer lifted off a rounder leg.
Version 1.29 draws the new body's skin where a slimmer body or a bare breast left a hole, and hides specks of a nipple behind fine cloth.
Cloth between the legs also keeps its author's balance between them, so a narrow strip no longer pinches when seated, and follows the legs evenly along its length.
Skin level with a stocking is pressed under it too, where it showed as a speck.
Version 1.30 also draws the new body's skin in a hole a strap lies over, as under a breast that hangs lower than the one the garment was made on.
Version 1.31 fits a garment whose options draw one of two whole versions of it, as a bra worn or pulled down, once for each, and keeps the skin behind stockings its mod draws instead of the bare leg.
Version 1.32 brings the bands of such stockings back over the skin.
Version 1.35 keeps the line of a cup's edge where a bra squeezes the breast.
Version 1.36 lays a top flat where it holds the shape of a nipple, the old body's or the new one's.
Version 1.37 no longer crumples fur tufts and other cloth that landed beside the layer they lay behind, moves a skirt whose hips cannot be read onto wider hips instead of leaving it inside them, and says when more skin shows than as made.
Version 1.38 gives legs that end in bare feet the new body's skin, and drops Eve's pubic hair as the other bodies' is.
Version 1.39 drops Eve's nail polish too: 1.38 could name its material first, and on another body such legs were not drawn at all.
Version 1.40 refits piercings that come with no outfit, such as a pack of nipple piercings and hip dermals on a ring, each carried whole.
Version 1.41 draws bare skin that stands up to 45 mm before the garment's own; past 35 mm 1.40 left it cut.
Version 1.42 rigs a top's waist as the legs it is asked for, where a body mod's chest and legs sizes follow different belly bones, so the skin no longer parts there as the belly moves.
Version 1.43 reads a size the mod names in its own words, for the outfit's legs apart, and refits garments with no body skin by it or by their cloth. It also carries a high waistband onto the new chest, for legs asked for with `targetTop`, draws the new body's skin where the fit uncovers what its author had hidden, and brings loose cloth back that clearing the body had carried further off it than needed.
Version 1.44 has loose cloth follow a bust larger than its author's as the skin under it does.
Version 1.45 has skin right under cloth go no further with the bust than that cloth.
Version 1.46 has skin right under the cloth of a top or legs follow all of that cloth's bones, so another race's build or a stance brings none through (between the legs it keeps its own share of the thighs), takes the body a `sourceHint` names where two bodies of one mod score alike, and leaves cloth its author hid deep inside the body, such as a waistband's lid, where the garment draws no skin of its own.
Version 1.47 clears faces drawn 100 mm across, leaves the fine cloth of bottoms smooth over the belly, keeps a loose piece such as a scarf in front of the cloth under it, takes the size a `sourceHint` names for skin its author reshaped, and takes `outfitLegsBody`.
Callers can record the version with each model and refit it when the minor increases.

## Calls

`ListSizes` reads a body mod's manifest on the caller's thread and lists its sizes for the slot (`_top`, `_dwn`, `_glv`,
`_sho`) and the model race code (`0201` for a Midlander woman). A size's `Rel` is what a request names. It returns an
empty list when the folder is not a readable mod. A shoe or glove request (1.6) names the sizes of the leg or arm it
reaches, so list `_dwn` for a shoe and `_top` for a glove; `_sho` and `_glv` list a body's feet and hands.

`Start` checks the request on the caller's thread and queues it. It answers job `0` and the reason when it refuses: bad
JSON, Proteus switched off, a missing file, or 8 refits already waiting. Jobs run one at a time, off the framework
thread, for seconds to minutes each.

`Result` gives a job's state: `queued`, `running`, `done`, `failed` or `unknown`. A `done` job carries the model; a
`failed` one carries the reason. Either is handed over once, then forgotten. Proteus remembers the last 16 finished jobs;
past that the oldest is dropped and reads as `unknown`. Poll every frame or every few frames; each call is a dictionary
lookup.

`Cancel` (1.2) forgets a `queued` or `running` job and answers `true`; it answers `false` for a finished or unknown job,
which stays as it was. A cancelled job reads as `unknown` at once. A queued one never runs. A running one stops at its
next stage (reading the source size, building the body pairs, the hips, the plan), so the next job is not held behind
a refit nobody will collect; a plan already under way runs to its end, and its model is dropped. A caller that moves on
from a garment cancels its job rather than leaving it to run.

## Request

The request is a JSON object; property names are case-insensitive.

- `garment`: full path of the `.mdl` to refit, as the game draws it (Penumbra's resolved path for the player).
- `slot`, `race`: as for `ListSizes`.
- `sourceBody`: full path of the body mod folder the garment was made on.
- `sourceSize`: the `Rel` of the size it was made on, or null to read it off the garment's own body mesh, as the Studio
  does. A reading below a guess is refused. For a shoe or glove (1.6), a `_dwn` or `_top` size, as `targetSize`.
- `sourceHint` (1.3, with no `sourceSize`): how the garment's mod names its size, as the caller read it off the option
  serving the garment, or off the mod's name or description. Before 1.43 one size word (`M`, `Medium`, `XL`), anything
  else being refused; from 1.43 any text (`YAB Medium_Buff`, `sc small`), its lines tried in order. It is used when the
  body mesh reading cannot tell its best size from another, to pick among the sizes near it, and for a garment
  that draws no body skin; the message then says so. A clear reading of the skin wins over it, and a hint that names
  none of the sizes changes nothing, except that a word only some of the tied sizes carry picks among them (1.46: `YAB`
  for a mod that holds YAB's sizes beside Rue+'s). A Proteus older than 1.3 ignores it.
- `outfitLegsHint` (1.43): the `sourceHint` of `outfitLegs`, as the legs' own request gives it, or null.
- `sourceSelected`: the source body mod's ticked options (`{ "group": ["option"] }`), or null for its defaults.
- `targetBody`: full path of the body mod folder to refit onto; the same folder as `sourceBody` refits between its sizes.
- `targetSize`: the `Rel` of the size to refit onto: for a shoe a `_dwn` size, for a glove a `_top` size (1.6).
- `targetSelected`: the target body mod's ticked options, or null for its defaults.
- `targetLegs` (1.1, `_top` only; 1.16, an accessory too): the `Rel` of the target body's `_dwn` size the top's hem, or
  the accessory, moves onto, or null to leave the hips out as 1.0 did.
- `outfitLegs` (1.1, with `targetLegs`): full path of the legs model worn with the top or accessory, as the game draws
  it. The hips the top was made on are read off that model's own body mesh; null reads them off the top's hem, which is
  a weaker reading. From 1.24 those legs are also refitted beside the top, and the top's cloth is kept outside theirs
  wherever the author had it outside, by up to 1 mm: a corset's hem over a waistband. The top's job takes that much longer,
  and the legs' own job, asked for with an equal request within 5 seconds of it, then gives that same fit at once.
  From 1.27 a shoe brings it too, without `targetLegs`: a boot with no body skin is read by those legs, and any shoe that
  reaches the leg is kept outside them the same way, as a boot over the stockings of its outfit. An older Proteus refuses it.
- `outfitLegsBody` (1.47, with `outfitLegs`): full path of the body mod folder those legs were made on, or null when it is
  `sourceBody`. A pack can put a top made on one body over legs made on another. Such legs are refitted from their own body
  and tell nothing of the hips the top was made on. Their own job then brings no `outfitTop`.
- `targetTop` (1.43, `_dwn` only): the `Rel` of the target body's `_top` size the waistband moves onto, once it rises
  20 mm or more over the source's legs body. Null leaves cloth above the hips to the legs body's edge, as before 1.43, and
  high-waisted trousers may then sink into the waist.
- `outfitTop` (1.16, an accessory; 1.27, a glove too; 1.43, legs with `targetTop`): full path of the chest model worn with
  it, as the game draws it, whose own body mesh tells the chest size it was made on. A glove uses it only when it carries
  no body skin. Before 1.27 a glove that brings it is refused. For a top's `outfitLegs` to be the legs' own job too, the
  legs name the top's `targetSize` as `targetTop` and the top itself as `outfitTop`.

An accessory (1.16, `slot` one of `_nek`, `_ear`, `_wrs`, `_rir`, `_ril`) names `targetSize` as a `_top` size, and
`targetLegs` as a `_dwn` size when it brings `outfitLegs`, and no `sourceSize`. With `outfitTop` or `outfitLegs` it is a
piece of that outfit; with neither (1.40, refused before) it is read as piercings, `targetLegs` then being the size those
on the hips move onto.

## What the refit does

It follows the headless CLI's single-size path (`Proteus.Refit` with `--legs-to` when `targetLegs` is given, without
`--chest-*` or hands), starting from the Studio's default "keep shape" pieces. A top's skirt, belts and straps hang over
the hips, so a top refitted onto a body with wider hips needs `targetLegs`; without it they stay inside the new hips.
When the hips cannot be read, the top is refitted with the chest alone and the message says so; a hem that cannot tell
sizes apart which score within 0.25 mm of each other (shapes of one size, such as Rue+'s Watermelon Crushers A, B and C)
takes the closest, which moves it alike. From 1.37 a hem no size can be read from, and that would sink into the new hips as it
is, takes the size it clears best: "Buttoned Mini Dress", made for YAB, was left inside RueXB+'s hips all round. Where the new body's
covered nipples stand prouder than the old body's, they are smoothed 2 mm past that difference, which the CLI and the
Studio do not do: coarse cloth over the tip is otherwise left with the nipple through it. When skin still shows more
than 0.5 mm through the cloth within 30 mm of a smoothed tip, the refit runs once more with the nipples flattened by
that depth and 1 mm more, keeps whichever shows less, and the message says so; that second run doubles the job's time.
Last (1.5), wherever the garment's own skin still comes through a cloth face by 0.5 mm or more, that skin is pressed
in behind the face, as an author presses a thigh under a stocking band: the new body's skin goes in without the presses
the author gave the old one. This step only moves skin. Skin joined to cloth stays in place. At an open edge
where another model continues, a vertex moves only to clear a direct crossing. From 1.7 skin by a face's rim counts as much as skin through
its middle, as under a stocking band of narrow faces or by a bra's seam over a nipple, and the press runs again, up to
four times while skin still shows, keeping the round that shows least: skin pressed in behind one face can still stand
through the next. From 1.8 skin within 30 mm of a nipple the refit located is read up to 25 mm through, not 10: the
refit's nipple smoothing leaves RueXB+ Puffy's nipples (18 mm proud) as they are, and they stood 15-19 mm through tops
made for Rue+. From 1.13 that holds for every located nipple prouder than the old body's, smoothed or not, and skin
of any facing counts there, as an areola's rim curling under the breast. A press that leaves skin more than 10 mm
through by the nipples is replaced by one read at the usual depth: that skin is cloth the refit left inside the breast,
and pressing toward it only digs into the breast. From 1.9 a fine pass follows: skin through any face by 0.01 mm or more (0.05 mm before 1.29), up to 2 mm, small faces
included, is pressed the same way, as under a stocking drawn 0.4 mm over the skin, where the new skin rose 0.05-0.5 mm
through in spots too fine for the main press. Through a face with no edge over 15 mm it reads no deeper than 2 mm,
since deeper is another surface. Pressing it can uncover cloth sunk under the skin, which the main press then presses;
the fine pass is kept only when skin past 0.5 mm shows no deeper, through no more faces, than before it. The message says how deep it went.

From 1.27 the cloth is read too, every 4 mm across each face: the press reads skin at its vertices, and a strap 5 mm wide
can cross a skin triangle 25 mm across that stands through it with every corner beside it, as the thigh did by 0.3-1.1 mm
through "Dragon Princess"'s hip straps onto RueXB+. Where the author had the cloth over their own skin and it is up to
2 mm under now, the triangle's corners go in together. An open skin edge and the skin by the nipples stay, and so does
any place where pressing would sink other cloth deeper, as in a crease. From 1.31 a place where pressing brings other skin
through stays too, while the rest of the garment is still pressed, and cloth level with the author's skin counts as over it
when custom attributes draw one instead of the other: "Cowkini"'s stockings are the leg skin itself in another material.
From 1.32 skin drawn only while such cloth is not is left out of what the author had: the bare thigh swells over the place of
the stockings' band, which stayed under the new skin all round.

From 1.35 a top's cloth over skin its author squeezed 8 mm or more out of the old body's shape follows that skin, matched
to the new body by texture coordinate, instead of the old body's nearest skin. The bra of "Cowkini" squeezes the breast by
up to 17 mm, and the skin nearest its cups' edges flipped round the nipple: points 3 mm apart landed 13 to 20 mm apart.
Only a top holding a second version of itself with the same skin unsqueezed follows it: skin off its place is otherwise a
chest of another size, and following that dents the cups. The rims of such a top are then evened out along themselves,
since the passes that clear the skin lift them point by point into short zigzags.

From 1.36 a woman's top fitted from one body to another is laid on the breast's own curve where its cloth holds a nipple's
shape, as worn cloth spans it. The shape is read off the finished cloth, against a curve fitted to it 22 to 36 mm round each
spot: over the new nipple, where the refit carried the one its author drew over the old body's, and in a lump by them that
stands 1.5 mm or more past what the author had there. All the cloth at a spot moves alike, so layers keep their order; the
skin behind goes back only as far as it has to, and what moved is shaded as that curve. What only the outer cloth
has, as a bow or a button, stays, and so does a loose jacket, a bare breast and one crossed by a strap.

From 1.37 a point that lay behind another layer, either of them a piece no larger than 80 mm, is brought back behind it only
when it landed within 5 mm of its place along that layer. The tufts of "Frostfang"'s fur land farther off onto a larger breast, and pulled back one by one they crumpled.

From 1.37 the message of a done job also says `More skin shows through than as made`, with the pixels (about 1 mm² each), when
the finished top or legs show over 100 of them more through the cloth than the garment did on the body it was made on.
Only the middle of a patch 3 mm wide or more counts, not a sliver along a trim. The garment is
looked at from 24 sides round the chest, waist, hips and thighs, and the side that gained most is the one told. A caller
may look for these words to warn the wearer, and they stay as they are.

From 1.38 a foot that shares a skin mesh with the legs, in a submesh of its own, is parted from it, so the legs take the new
body's skin and the foot stays the author's. "Isabella"'s old legs were kept whole for it before, and their belly stood
1 to 4 mm through the top at the navel. A shoe keeps its foot and leg together.

From 1.28 legs' cloth its author laid within 2 mm of the skin, 40 mm or more below the crotch, is left where it lands and
the skin is pressed under it, as a top's fine cloth is from 1.22. Lifted clear face by face instead, "Dragon Princess"'s
stockings, 0.3 mm off the leg at the hem as made, stood up to 5.3 mm off RueXB+'s there, a gap seen from below.

From 1.29 the new body's skin is also drawn where it lies up to 25 mm behind the garment's own, with that skin running on
all round. The skin is cut to follow the author's, and where the new body is slimmer than theirs that cut left holes: over
the cups of "Cultist - Rising Star" (Large) onto RueXB+ Puffy, and in the bottoms made on Rue+'s LavaRue legs. Skin up to
35 mm before the garment's own is drawn too, as the body stands, where no cloth lies near any of it whichever of the
garment's options is on: over a bare breast, as on "Exposed Bikini", the cut took the nipples and the skin under them.
From 1.30 cloth near it stops this only where the skin would come through that cloth: with cloth behind the skin and none
within 5 mm before it. A strap of "Dragon Princess" lies over one end of the crease under each breast, and beside it the
hole stayed open. Which side of the garment's skin the body stands is read from that skin's triangles, as laid on the new
body, and no longer from the normals it was made with. From 1.31 the end of the garment's own skin stops this only within
12 mm of the hole itself, not of a ball round it: the crease under RueXB+ Puffy+Buff's breasts is 140 mm long.
From 1.41 the 35 mm is 45 mm: the sides of RueXB+'s breasts stand 39 mm out of the skin of a top made on YAB Medium.
Where a cup's edge crosses such a hole and the skin would come through the cup, that skin is drawn laid flat.

Last of all, from 1.29, a top onto another body mod is looked at from five sides, and skin still seen by a located
nipple with cloth all round it and cloth up to 25 mm behind it goes behind that cloth. The press reads small faces no
deeper than 2 mm, so where fine cloth lies over RueXB+ Puffy's nipples it left specks 2 to 15 mm through, as on "Tira's
Basic Crop Top". Skin seen through an opening has no cloth behind it and stays. The round that shows least is kept, and
none when none shows less.

From 1.31 a garment whose custom attributes (`atrx_`) switch between two whole copies of its skin, each with its own cloth,
is fitted once for each, without the other's parts, and both fits are written into the one model under those attributes. The
message gives both results. Read as one garment, "Cowkini"'s chest was put in once for a bra worn and the same bra pulled
down, and pressed up to 33 mm in to lie behind both. Copies are two versions when most of the UVs of each are the other's.

From 1.10 a top can keep two overlapping torso meshes when one switch shows the full torso and another shows
a cut torso alongside the cloth that covers its opening. The refit reshapes both meshes instead of filling the opening
with the target body's skin. It measures nipple clearance with the cloth on and presses each torso only against
the cloth worn with it. Each round checks large and small faces together. It also checks shared details that can
sink at least 1 mm into a skin triangle without any skin vertex crossing the cloth. The covering cup is excluded
from this reverse check because it spans the cutout. Each torso keeps its best result over at most 12 rounds.
Version 1.11 also covers two full shapes, such as a chest compressed under a bra or a thigh under a stocking
band. The model must carry two overlapping skin options for that slot, with only one switched with the cloth.
The refit checks overlap against the other skin's surface so small differences in the author's shaping survive.
For each option the press also checks skin edge midpoints and triangle centres for crossings and checks the
cloth against the skin down to 0.01 mm. The caller need not specify which option is visible.

From 1.12, when a transfer folds the fabric, the refit tries smoothing the movement around the switched skin
at two scales. It keeps the result with fewer folds and holds the seams next to other gear. During the press,
neighbouring skin triangles share corrections to keep their original facing.

The checks use the model at rest and, but for a top's or shoe's `outfitLegs`, only the cloth and skin in that model. They cannot
judge material transparency or how separately fitted pieces move together in a pose.

A shoe or glove (1.6) keeps its foot or hand exactly as made, and only the leg or arm it reaches is refitted, as the
Studio's Body size tool does: a stocking or boot shaft follows the new legs, a sleeve or glove cuff the new arms. Its
own skin is moved with it and drawn like the new body's, never swapped for the new body's skin, which ends where the
body's arm or leg ends and pulled a glove's wrist 10 mm off its kept hand. Its
size is read off the leg's or arm's skin, else off how its cloth sits on the source body's legs or arms; sizes that
differ only where it does not reach (legs parting above the knee, a body's arms alike at every chest size) take the
closest, as a top's hem does. A piece that reaches no leg or arm (a plain shoe) is refused: it keeps its own shape and
there is nothing to refit. The skin press runs on it too. One with no body skin at all, such as a leather boot up to the
thigh, is refused without `sourceSize` or the outfit's legs or top to read it by (1.27); its cloth must still lie along
that leg or arm.

A piece on an accessory slot (1.16) is refitted when it lies on the skin: authors put tattoos, body paint and decals on a
ring or bracelet slot as a thin skinless shell over the body they made the outfit on, and a wider body's skin rises
through it. Its sizes are read off the outfit's top and legs. At least 90% of its cloth points must lie within 3 mm of
that body's skin, the forearm and hand left out, and each part with 5% of them or more moves it with its body pair, as
Proteus's automatic refit moves an accessory garment (cloth cleared of the new body wherever it is buried). A piece that
does not lie on the skin is refused and keeps its shape, such as real jewellery. The exception, since 1.26, is a garment
on the bracelet slot, such as sleeves or arm warmers: covering at least 2.9% of the source body off the forearm and hand,
on one part only, with its cloth clear of that body, it is refitted by that part as made and not laid on the skin.

An accessory with no outfit (1.40) is refitted when it holds piercings: pieces up to 110 mm across that touch the body's skin
off the forearm and hand, apart from each other by about 1.5 mm or more. Each is carried whole and never bent: turned and
moved with the skin it goes through, by texture coordinate, and given one set of that skin's weights. A bar or ring is
sized evenly to that skin, between half and twice its size, since authors cut them for one nipple shape: Rue+ draws its own
barbell half as large as "Pierce Me Pretty"'s for RueXB+. It is then moved in or out by up to 6 mm, and made up to 30% smaller,
until what was inside the skin is inside again. The two ends of a bar whose hidden middle is left out move as one. The size it
was made on is the one whose skin the pieces lie closest to, and of those within 2 mm of it the one the model's folders
name (`exqb nipples`). Pieces the same attributes draw stay as made when one of them is larger, such as a chain, or touches
no skin. When none is left, as with a real ring, earring, bracelet or necklace, the request is refused.

It does not yet bring
along the hands, a legs garment's chest, or the racial bake, so the garment and the target body must be for the same
race. A refit that brings in the new body's underwear is refused, because that material has to be saved into a mod
beside the model.

A `done` job's message names the sizes it went from and onto, and how each was read.

## Skin textures

One more label carries a skin texture, such as a tattoo mod's body texture, from the body layout it was drawn for to the
one a character wears. It is served beside the refit, under the same prefix, by
`Proteus/Interop/SkinTextureIpcProvider.cs`. It does not change the refit API's version: a caller tells whether a build
offers it by whether the label is registered.

| Label | Kind | Arguments | Returns |
|---|---|---|---|
| `Proteus.Refit.ConvertSkinTexture` | Func | `byte[] rgba, int width, int height, string from, string to` | `(byte[]? Rgba, int Width, int Height, string Message)` |

`ConvertSkinTexture` takes red, green, blue and alpha bytes, `width` pixels a row, and two layouts: `bibo` (the body
material `_bibo`), `gen3` (`_b` or `_eve` under `/obj/body/`) or `gen2` (the vanilla body's `_a`). It answers a 4096 square texture, or 2048 by 4096 for the vanilla layout, with every channel moved as it is (a mask
kept in alpha moves with the picture) and pixels no map reaches left transparent black. It answers null and the reason
when the pixels do not match the size or no downloaded map joins the two layouts. It runs on the caller's thread for
seconds, the first call for a pair longer while its map loads, so call it off the framework thread.

Content made this way is covered by Part 1, section B of the Proteus Licence, like everything else Proteus makes.
