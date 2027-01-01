# Modeling and animating Orbit Valley

[Back to Orbit Valley](README.md#modeling-and-animation)

I modeled and animated the characters, props and environments in Blender. I used the gameplay camera to decide where to put detail. On the slope, the rider’s silhouette matters most. At the lodge, players can get close enough to read the cash register.

## The rider and the NPCs

I gave the rider a large head, short limbs and a small shell that’s easy to spot from the follow camera. I started with a neutral pose, then checked how the knees, arms and shell lined up once the rider settled onto the board.

<img src="media/3D%20Modeling/playermodel2.png" width="49%" alt="Rider mesh in a neutral pose with the rig visible"> <img src="media/3D%20Modeling/playermodel.png" width="49%" alt="Textured rider beside the rig in a snowboarding stance">

<img src="media/3D%20Modeling/playermodel3.png" width="49%" alt="Side view of the shell and the character rig"> <img src="media/3D%20Modeling/anim.gif" width="49%" alt="Blender animation playback showing the rider and rig side by side">

I built the NPCs from the player model. Keeping the same proportions tied the cast together, while changes to the ears, nose and antlers gave each judge a distinct silhouette. The deer, beaver and rabbit share one sign-raising animation.

![The deer judge in Blender before and after materials](media/3D%20Modeling/npc.png)

## Baby Bear Lodge

I blocked out the room around the check-in counter. The long bench leaves the middle of the floor open, and the row of colorful boards behind Rupert draws attention to the place where players sign up.

<img src="media/3D%20Modeling/lodge.png" width="49%" alt="Untextured lodge with the bench and counter in place"> <img src="media/3D%20Modeling/lodge2.png" width="49%" alt="The furnished lodge with materials and signage">

## Board graphics and screen textures

The board rack was a chance to give the lodge a personal touch. I designed graphics for the long, narrow shape of each board, pairing vertical lettering with mountain peaks, animal faces and bold blocks of color. You can still pick out the bright green board from across the room.

<img src="media/3D%20Modeling/2.png" width="49%" alt="Blue mountain and snow-themed board graphics"> <img src="media/3D%20Modeling/3.png" width="49%" alt="Orange wing emblem and monochrome lettering">

<img src="media/3D%20Modeling/4.png" width="49%" alt="Wolf, bright green lettering and star designs"> <img src="media/3D%20Modeling/5.png" width="49%" alt="Dark and rose-colored board designs">

![The finished boards lined up behind Rupert at check-in](media/3D%20Modeling/snowboards.png)

I also drew two screens for the cash register. Rupert sees a keypad and item list, while the customer sees an order summary for a snowboard. That small difference makes the counter feel like a working rental desk.

<img src="media/3D%20Modeling/CashRegisterBack.jpg" width="49%" alt="Cashier screen with item rows and keypad"> <img src="media/3D%20Modeling/CashRegisterFront.jpg" width="49%" alt="Customer display with a snowboard order">

## Snow on the rocks

Players rarely get a close look at the rocks, but bare stone stood out in the blizzard. I used a shader to build up snow across the upper surfaces, then baked the result into textures. That kept the patches of exposed stone without having to run the Blender shader in-game.

<img src="media/3D%20Modeling/rockshader1.png" width="49%" alt="Rock material before adding snow"> <img src="media/3D%20Modeling/rockshader2.png" width="49%" alt="Snow accumulating on the upper face of the rock in Blender">

<img src="media/3D%20Modeling/BakedSnowRock.png" width="32%" alt="Baked snow and stone texture 1"> <img src="media/3D%20Modeling/BakedSnowRock1.png" width="32%" alt="Baked snow and stone texture 2"> <img src="media/3D%20Modeling/BakedSnowRock2.png" width="32%" alt="Baked snow and stone texture 3">

## The chairlift and village

The chairlift and village help players judge distance. The repeating seats give a sense of speed as they pass, and the village grows from a distant cluster of roofs into a row of buildings framing the finish. I kept the chair frame thin so players can see the slope through it.

<img src="media/3D%20Modeling/chairlift.png" width="49%" alt="Chairlift seat beside its wireframe in Blender"> <img src="media/3D%20Modeling/village.png" width="49%" alt="Village buildings arranged along the base of the mountain">
