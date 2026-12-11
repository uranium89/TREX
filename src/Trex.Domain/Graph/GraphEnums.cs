namespace Trex.Domain.Graph;

public enum AssetType
{
    Host,
    IpAddress,
    Port,
    Service,
    Endpoint
}

public enum AssetRelationship
{
    Contains,
    ResolvesTo,
    ListensOn,
    Exposes,
    References
}

public enum ExplorationNodeType
{
    Goal,
    Intent,
    Fact,
    Finding
}

public enum ExplorationCoverage
{
    Unexplored,
    InProgress,
    Explored,
    Denied,
    Unknown
}

public enum ExplorationEdgeType
{
    DependsOn,
    Supports,
    Contradicts,
    References,
    AnchoredTo
}