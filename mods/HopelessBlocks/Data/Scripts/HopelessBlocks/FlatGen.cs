// HopelessBlocks - FlatGen.cs
//
// THE GENERATOR. PURE: a function from a world position to a block, with no
// state, no engine reference and no randomness. Two machines asked the same
// question get the same answer, which is the condition the whole multiplayer
// story rests on.
//
// This is the flat world, and the layer boundaries are Minecraft's own rather
// than chosen: bedrock floor at the bottom of the build range, deepslate up to
// y 0, stone above that, soil under a grass top, sea level at 62 so the plain
// stands one block above it.
//
//     y  319        build limit (not written; storage default is air)
//     y   64        where the player stands
//     y   63        grass block      <- the surface
//     y   58..62    dirt
//     y    0..57    stone
//     y  -63..-1    deepslate
//     y  -64        bedrock          <- unbreakable floor
//
// THE LAYER STACK IS A TABLE, NOT A CHAIN OF IFS, AND THAT IS NOT A STYLE CHOICE
// The first version of this file wrote the stack as `if (y <= StoneTopY) return
// Stone;` against const ints, and wrote a separate LayersAreConsistent() to check
// them. The compiler folded every comparison in the checker to a constant and
// reported nine `unreachable code` warnings: THE CHECK COULD NOT FAIL. It was a
// check that prints. Reading the stack out of a static readonly table fixes the
// cause - the checker now examines runtime data - and removes the duplication
// that made two places able to disagree in the first place.
//
// WHAT IS DELIBERATELY NOT HERE
// No noise, no biomes, no caves, no ores. Not because they are hard, but because
// this file is the one thing a first build has to prove: that a 1 m voxel written
// with binary content comes out of the mesher as a cube. A flat plain either
// looks like Minecraft or it does not, and nothing about it can be blamed on a
// generator being wrong.

namespace HopelessBlocks
{
    // One layer of the column: everything up to and including TopY is Block,
    // unless a lower layer claimed it first.
    public struct Layer
    {
        public int TopY;
        public BlockId Block;
        public Layer(int topY, BlockId block) { TopY = topY; Block = block; }
    }

    public static class FlatGen
    {
        // Bottom to top. The only description of the world's lithology there is.
        public static readonly Layer[] Stack = new Layer[]
        {
            new Layer(World.BedrockY,      BlockId.Bedrock),     // -64
            new Layer(World.DeepslateTopY, BlockId.Deepslate),   // -63 .. -1
            new Layer(World.StoneTopY,     BlockId.Stone),       //   0 .. 57
            new Layer(World.DirtTopY,      BlockId.Dirt),        //  58 .. 62
            new Layer(World.SurfaceY,      BlockId.GrassBlock),  //  63
        };

        public static BlockId At(int worldX, int worldY, int worldZ)
        {
            if (!World.InsideHorizontal(worldX, worldZ)) return BlockId.Air;
            return Column(worldY);
        }

        public static BlockId Column(int worldY)
        {
            if (worldY < World.MinY || worldY > World.MaxY) return BlockId.Air;
            for (int i = 0; i < Stack.Length; i++)
                if (worldY <= Stack[i].TopY) return Stack[i].Block;
            return BlockId.Air;
        }

        // The highest solid block in a column. For spawn placement and for the
        // generator's own sanity check.
        public static int SurfaceAt(int worldX, int worldZ)
        {
            if (!World.InsideHorizontal(worldX, worldZ)) return World.MinY - 1;
            for (int y = World.MaxY; y >= World.MinY; y--)
                if (!Blocks.IsAir(Column(y))) return y;
            return World.MinY - 1;
        }

        public static int TopOfStack()
        {
            int top = World.MinY - 1;
            for (int i = 0; i < Stack.Length; i++)
                if (Stack[i].TopY > top) top = Stack[i].TopY;
            return top;
        }

        // Reads the TABLE, at runtime, so it is a check that can actually fail.
        // Returns null when the stack is sound, or the reason when it is not.
        public static string StackFault()
        {
            if (Stack.Length == 0) return "the layer stack is empty";

            if (Stack[0].TopY != World.MinY)
                return "the bottom layer must end at the world floor";

            for (int i = 0; i < Stack.Length; i++)
            {
                if (Blocks.IsAir(Stack[i].Block))
                    return "layer " + i + " is air, which the stack cannot contain";
                BlockDef d;
                if (!Blocks.TryGet(Stack[i].Block, out d))
                    return "layer " + i + " names a block with no definition";
                if (d.SubtypeName == null)
                    return "layer " + i + " names a block with no voxel material";
                if (Stack[i].TopY < World.MinY || Stack[i].TopY > World.MaxY)
                    return "layer " + i + " ends outside the build range";
                if (i > 0 && Stack[i].TopY <= Stack[i - 1].TopY)
                    return "layer " + i + " does not rise above layer " + (i - 1);
            }

            if (TopOfStack() != World.TopWrittenY)
                return "the stack's top and World.TopWrittenY disagree";
            if (World.StandY != TopOfStack() + 1)
                return "the player would not be standing on the top layer";

            // Walked, not reasoned about: solid all the way up, air all the way
            // above, no hole and no floating slab.
            for (int y = World.MinY; y <= TopOfStack(); y++)
                if (Blocks.IsAir(Column(y)))
                    return "there is a hole in the column at y " + y;
            for (int y = TopOfStack() + 1; y <= World.MaxY; y++)
                if (!Blocks.IsAir(Column(y)))
                    return "there is solid rock above the surface at y " + y;

            // Bedrock has to be the floor and has to be the only unbreakable
            // layer, or the world has either no bottom or a second one.
            if (Stack[0].Block != BlockId.Bedrock)
                return "the floor layer is not bedrock";
            for (int i = 1; i < Stack.Length; i++)
                if (!Blocks.Breakable(Stack[i].Block))
                    return "layer " + i + " is unbreakable and is not the floor";

            return null;
        }

        public static bool LayersAreConsistent() { return StackFault() == null; }
    }
}
