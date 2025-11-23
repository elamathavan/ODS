using System.Collections.Generic;

public class TokenResponse
{
    public dynamic data { get; set; }
}

public class ManifestResponse
{
    public List<ManifestDay> data { get; set; }
}
public class ManifestDay
{
    public List<Journey> journeys { get; set; }
}
public class Journey
{
    public List<Segment> segments { get; set; }
}
public class Segment
{
    public SegmentIdentifier identifier { get; set; }
    public List<Leg> legs { get; set; }
}
public class SegmentIdentifier
{
    public string carrierCode { get; set; }
    public string identifier { get; set; }
}
public class Leg
{
    public string legKey { get; set; }
    public LegDesignator designator { get; set; }
}
public class LegDesignator
{
    public string origin { get; set; }
    public string destination { get; set; }
    public string departure { get; set; }
}

public class ManifestLegResponse
{
    public ManifestLegData data { get; set; }
}
public class ManifestLegData
{
    public PassengerCounts passengerCounts { get; set; }
    public List<Passenger> passengers { get; set; }
}
public class PassengerCounts
{
    public int noShow { get; set; }
}
public class Passenger
{
    public string recordLocator { get; set; }
    public string passengerKey { get; set; }
    public PassengerName name { get; set; }
    public PassengerJourney journey { get; set; }
}
public class PassengerName
{
    public string title { get; set; }
    public string first { get; set; }
    public string last { get; set; }
}
public class PassengerJourney
{
    public PassengerSegment segment { get; set; }
}
public class PassengerSegment
{
    public PassengerLeg leg { get; set; }
}
public class PassengerLeg
{
    public string unitDesignator { get; set; }
    public int unitAssignmentWeight { get; set; }
    public int boardingSequence { get; set; }
    public string compartmentDesignator { get; set; }
}
