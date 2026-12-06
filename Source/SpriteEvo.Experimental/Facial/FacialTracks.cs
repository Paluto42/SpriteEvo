using SpriteEvo.Api;

namespace SpriteEvo.Experimental
{
    // 默认动作与面部表情分层轨号。
    [PublicApi("1.0.0-rc.1", ApiStability.Experimental)]
    public static class FacialTracks
    {
        public const int Body = 0;
        public const int Overlay = 1;
        public const int Expression = 2;
        public const int Blink = 3;
        public const int Mouth = 4;
        public const int Reaction = 5;
    }
}
