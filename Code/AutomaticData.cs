using Colossal.Serialization.Entities;
using Traffic.Components.LaneConnections;
using Unity.Entities;

namespace AutoLaneBalance;

public struct AutomaticJunction : IComponentData, ISerializable
{
    public int AlgorithmVersion;
    public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter => writer.Write(AlgorithmVersion);
    public void Deserialize<TReader>(TReader reader) where TReader : IReader => reader.Read(out AlgorithmVersion);
}

[InternalBufferCapacity(0)]
public struct AutomaticSource : IBufferElementData, ISerializable
{
    public ModifiedLaneConnections Value;
    public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter => Value.Serialize(writer);
    public void Deserialize<TReader>(TReader reader) where TReader : IReader => Value.Deserialize(reader);
}

[InternalBufferCapacity(0)]
public struct AutomaticConnection : IBufferElementData, ISerializable
{
    public GeneratedConnection Value;
    public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter => Value.Serialize(writer);
    public void Deserialize<TReader>(TReader reader) where TReader : IReader => Value.Deserialize(reader);
}
