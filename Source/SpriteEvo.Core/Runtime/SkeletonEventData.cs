namespace SpriteEvo.Runtime
{
    public readonly struct SkeletonEventData
    {
        public int Track { get; }

        public string Name { get; }

        public int IntValue { get; }
        public float FloatValue { get; }
        public string StringValue { get; }

        public SkeletonEventData(int track, string name, int intValue, float floatValue, string stringValue)
        {
            Track = track;
            Name = name;
            IntValue = intValue;
            FloatValue = floatValue;
            StringValue = stringValue;
        }
    }
}
