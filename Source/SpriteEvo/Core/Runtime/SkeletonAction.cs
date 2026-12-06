namespace SpriteEvo.Runtime
{
    public readonly struct SkeletonAction
    {
        public string Id { get; }

        public string Payload { get; }

        public SkeletonAction(string id) : this(id, null)
        {
        }

        public SkeletonAction(string id, string payload)
        {
            Id = id;
            Payload = payload;
        }
    }
}
