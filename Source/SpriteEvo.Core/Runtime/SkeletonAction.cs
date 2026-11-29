namespace SpriteEvo.Runtime
{
    public readonly struct SkeletonAction
    {
        public string Id { get; }

        public string Payload { get; }

        public float NumericArg { get; }

        public SkeletonAction(string id, string payload, float numericArg)
        {
            Id = id;
            Payload = payload;
            NumericArg = numericArg;
        }

        public SkeletonAction(string id) : this(id, null, 0f)
        {
        }

        public SkeletonAction(string id, string payload) : this(id, payload, 0f)
        {
        }
    }
}
