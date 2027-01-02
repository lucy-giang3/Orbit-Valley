# Orbit Valley

**[Play Orbit Valley in your browser](https://lucy-giang3.github.io/Orbit-Valley/)** · Unity 6 · C# · URP

Come join the Annual Snowboarding Competition over at Orbit Valley!

![Slope run gameplay](media/run.gif)

I started with plans for a game involving a much larger ski resort and open-world play. For this demo, I narrowed the game down to a single competition so I could spend more time on the feel of riding/performing tricks and creating an immersive environment. 

## Snowboard Mechanics

To achieve a more realistic and convincing snowboarding feel, I looked to action shots of real snowboarders and grabbed the frames to get a reference for an animation cycle. From there, I added carving sway and squash-and-stretch anticipation on jumps to my own game character. 

As for the player controller, I wanted to balance freedom in movement with realistic limitations. While they are features meant for limiting the player, physics constraints like gravity and friction actually add to player experience because (1) they make for a more realistic and therefore more immersive world and (2) they force actions into meaningful choices. Difficulty creates value and as such, the constraint is what gives the player a sense of accomplishment when they succeed. When building worlds, it is also just important to preserve the suspension of disbelief. On the other hand, hard-limits can be frustrating and punishing. Players seek agency to do things they can't normally achieve in the real-world. Afterall, this is a video game and players generally judge a game by how responsive and rewarding it feels in their hands, rather than how faithfully it recreates real-life.

The first version of the player controller lost so much speed on uneven snow that a small bump could stop the rider. Lowering friction helped, but the board still needed to bite into a turn. In [SnowboardController](Assets/Scripts/Player/SnowboardController.cs) I project the board's heading onto the slope, separate forward and sideways motion, and increase lateral grip as the player carves. A downhill boost helps the board carry speed over bumps. It switches off on ramps so the launch follows the approach. Coyote time is also always a good trick for giving players more forgiveness in response time, thus reducing potential frustration.

I kept the rider's collision shape stable and rotate the visible model during tricks. That avoids unpredictable collisions halfway through a flip, but it means the game has to judge the landing explicitly. I compare the rider's up vector with the snow normal and check the rotation against the nearest half-turn. That lets the rider land facing either way. Touching down sideways, upside down, or still grabbing causes a wipeout.

Spins and flips share a limited turning force. Reversing direction takes time, and control drops on descent. Releasing the grab slows rotation gradually. The player has to decide when to stop a trick while there is still time to land it.

## Optimizing

### Occlusion Culling

The course generator targets **1,200 trees**. To keep the forest dense while reducing rendering work, I check each tree’s distance from the active camera and whether it falls inside a slightly padded camera view. Trees outside those limits return to a pool, ready to reuse farther down the slope. The extra margin keeps trees near the screen edges from popping in as the rider turns.

![Unity Scene view shows example of occlusion culling](media/occlusion-cull.gif)

| Problem | Implementation and tradeoff |
| --- | --- |
| Trees disappeared during camera cuts | The [terrain generator](Assets/Scripts/Environment/ProceduralSlopeGenerator.cs) culls against the active broadcast or gameplay camera. It refreshes immediately on cuts and reuses pooled trees between views. This shifts some work to camera changes. |
| Thousands of terrain samples need local bump heights | A spatial grid narrows each lookup to nearby bump candidates. Building the grid costs memory and setup time, but avoids scanning every bump for every sample. |
| A long course needs many floodlights | [NightCourse](Assets/Scripts/Environment/NightCourse.cs) checks distances every 0.2 seconds and enables lights within 115 metres of the rider. Distant fixtures stay visible without lighting the entire valley at once. |
| Procedural windows leaked onto roofs and foundations | An [editor bake](Assets/Editor/VillageBaker.cs) separates wall, roof, trim, foundation, window and door surfaces. The [village shader](Assets/Shaders/Village.shader) uses world-scale materials and per-window variation. Geometry edits require a rebake. |

### Procedural Map Generation
As this game was originally meant to encapsulate a large ski resort, I wrote a procedural generation pipeline so layout parameters like trail counts, tree density, and clearance could be tuned without manually hand-sculpting every run. For the demo, I dialed back those settings to produce a tighter, more focused slope. The [terrain generator](Assets/Scripts/Environment/ProceduralSlopeGenerator.cs) creates a downhill mesh (two submeshes for snow and trails) with variable grade steepness, a flat runout transition, boundary ridges, and multi-layered relief (i.e. kickers, mounds, rollers). Trail edges are computed from smoothed lookup tables and clipped directly across triangles to keep the snow/path seam clean. The script also scans each lane edge for open segments outside tree clearance, measures the net prefab's mesh bounds in local space (handling Auto or explicit up/length axes), and chains panels end to end with overlap so barrier nets follow both curves and slope pitch without gaps. This saved a lot of labor in needing to place the nets individually while lining them up with each other and accounting for the slope of the hill. The [chairlift generator](Assets/Scripts/Environment/ChairliftGenerator.cs)) raycasts between slopeBottom and slopePeak to place towers and renders the cable with a LineRenderer, and advances seats along cumulative arc length in Update().

## Environment Details

Roughly half of development time went into building the environment. I zoned into smaller details like baking snow onto rocks even if players might only catch them in passing. I found the process worth it because I took world-building as more of a cumulative craft. Low-poly worlds can still feel deeply immersive when the right elements, however small, are there to support player experience as a collective (i.e. nighttime lighting, cinematic camera work, snowfall, a moving chairlift, and sound effects).

### Trail Effects Against Snow
| Carving | Braking |
| --- | --- |
| ![Narrow curved groove following the tail](media/carve.png) | ![Wider carve and braking](media/brake.png) |

[The track mesh](Assets/Scripts/Player/SnowboardTrackEffect.cs) originally widened whenever the board turned across its direction of travel. That made a carve look like a skid. I moved the normal contact point to the animated tail marker and blend toward a full-width sweep only under braking.

### The Lodge

![The lodge and Rupert](media/lodge.png)

### The Slope
![The course under floodlights](media/course.png)

[Course audio](Assets/Scripts/CourseAudio.cs) uses separate wind, riding and braking loops. A landing gets a short impact sound. A drumroll and three card cues give the judges' reveal more suspense. The broadcast cameras, dialogue, instructions, race and results are phases of [one run controller](Assets/Scripts/DemoRun.cs), so the game can hand control to the player after the countdown and take it back for the finish. The dialogue sound effects and typewriter effects help add 'character' to the NPCs.

## UX (Player Experience)

### Feedback

The instructions teach one idea at a time. During a run, the compact guide can be hidden independently of trick names and the wrong-way warning. I use horizontal travel direction for that warning so a rider climbing a ramp still reads as moving down the course. Landing outside the trails fades the rider back to the center route.

![Judges revealing their scores](media/judges.gif)

A short combo window rewards linking tricks, while the [judging logic](Assets/Scripts/DemoRun.cs) weighs difficulty, successful landings and precision. Wipeouts deduct points after the score cap, so extra tricks cannot simply erase a crash. Except for when a perfect score (30) is obtained, the judges have a chance to give differing opinions (± 1-2) which also makes them feel more real to the player. Getting an immediate score and having the presentation of scores done in a fun suspenseful way, makes the result feel more addictive and makes the player want to try again. **Play again** skips the lodge for a quick retry.

## Modeling and animation

I modeled and animated all the 3D characters, props and environments. The deer, beaver and rabbit share a rig and score-raising animation. Species-specific features and staggered breathing distinguish them. [JudgesDesk](Assets/Scripts/JudgesDesk.cs) tracks the hand bones so each sign follows the animation once it leaves the table.

[Explore the 3D modeling and animation process](3D-Design.md)

## Repository scope

This portfolio contains the C# gameplay systems, editor tools, shaders and captured media. The full Unity project, source models, textures and audio are kept separately. The gameplay GIFs show a 360 spin grab, tree culling and the judges’ reveal. The [browser build](https://lucy-giang3.github.io/Orbit-Valley/) is the playable version. Built with Unity 6000.6.11f1, Universal Render Pipeline, Cinemachine and the Input System.
