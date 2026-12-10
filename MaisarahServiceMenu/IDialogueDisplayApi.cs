using Microsoft.Xna.Framework.Graphics;
using StardewValley.Menus;
using System;

namespace DialogueDisplayFramework
{
    public interface IDialogueDisplayApi
    {
        /*********
         * Render events
         *********/

        /// <summary>Raised before the portrait is rendered.</summary>
        public event EventHandler<IRenderEventArgs<IPortraitData>> RenderingPortrait;
    }

    public interface IRenderEventArgs<T>
    {
        /// <summary>The spritebatch used for rendering.</summary>
        public SpriteBatch SpriteBatch { get; }

        /// <summary>The current dialogue box being rendered.</summary>
        public DialogueBox DialogueBox { get; }

        /// <summary>Relevent display data for rendering.</summary>
        public T Data { get; }
    }

    public interface IBaseData
    {
        /// <summary>Horizontal offset of the element, in pixels.</summary>
        /// <remarks>** The UI is typically scaled up by four, so a displayed pixel is actually 4 pixels wide.</remarks>
        public int XOffset { get; set; }

        /// <summary>Vertical offset of the element, in pixels.</summary>
        /// <remarks>** The UI is typically scaled up by four, so a displayed pixel is actually 4 pixels wide.</remarks>
        public int YOffset { get; set; }

        /// <summary>Whether the offset should be anchored to the right of the screen.</summary>
        public bool Right { get; set; }

        /// <summary>Whether the offset should be anchored to the bottom of the screen.</summary>
        public bool Bottom { get; set; }

        /// <summary>Width of the element, in pixels.</summary>
        /// <remarks>** The UI is typically scaled up by four, so a displayed pixel is actually 4 pixels wide.</remarks>
        public int Width { get; set; }

        /// <summary>Height of the element, in pixels.</summary>
        /// <remarks>** The UI is typically scaled up by four, so a displayed pixel is actually 4 pixels wide.</remarks>
        public int Height { get; set; }

        /// <summary>The opacity of the element.</summary>
        public float Alpha { get; set; }

        /// <summary>The scale of the element.</summary>
        public float Scale { get; set; }

        /// <summary>The layer depth of the element for mods that enable this feature.</summary>
        public float LayerDepth { get; set; }

        /// <summary>Prevents any of the customizations to be rendered.</summary>
        public bool Disabled { get; set; }
    }

    public interface IPortraitData : IBaseData
    {
        /// <summary>The asset name of the texture to render.</summary>
        public string TexturePath { get; set; }

        /// <summary>Horizontal position of the source rectangle.</summary>
        public int X { get; set; }

        /// <summary>Vertical position of the source rectangle.</summary>
        public int Y { get; set; }

        /// <summary>The width of the source rectangle.</summary>
        public int W { get; set; }

        /// <summary>The height of the source rectangle.</summary>
        public int H { get; set; }

        /// <summary>Whether the texture should be used as a portrait tilesheet.</summary>
        public bool TileSheet { get; set; }
    }
}
