using System;
using System.Collections.Generic;

namespace UnrealEngine4.Formats;

/// <summary>
/// An animation montage: the sequences it plays one after another, and what it sets off along the way.
/// </summary>
internal sealed class UnrealMontage
{
	/// <summary>
	/// Something a montage or a sequence sets off as it plays: a sound, an effect, a stretch in which a blow lands.
	/// </summary>
	internal sealed record Notify( string Name, float Time, float Duration, string Class, UnrealProperties Properties );

	public List<(string Sequence, float Rate)> Segments { get; } = [];
	public List<Notify> Notifies { get; } = [];

	/// <summary>
	/// How long the montage plays for, in seconds.
	/// </summary>
	public float Length { get; private set; }

	/// <summary>
	/// Whether the montage goes round again when it ends, rather than ending.
	/// </summary>
	public bool Loops { get; private set; }

	public static UnrealMontage Read( UnrealExport export )
	{
		var montage = new UnrealMontage();
		var properties = export.Properties();
		montage.Length = properties.Float( "SequenceLength" );
		foreach ( var slot in properties.Array( "SlotAnimTracks" ) )
		{
			if ( slot is not UnrealProperties track || track.Struct( "AnimTrack" ) is not { } segments ) continue;
			foreach ( var item in segments.Array( "AnimSegments" ) )
				if ( item is UnrealProperties segment && segment.Object( "AnimReference" ).Name is { } name ) montage.Segments.Add( (name, segment.Float( "AnimPlayRate", 1 )) );
			break;
		}
		foreach ( var item in properties.Array( "CompositeSections" ) )
			if ( item is UnrealProperties section && section.String( "NextSectionName" ) is { } next && next != "None" && next == section.String( "SectionName" ) ) montage.Loops = true;
		montage.Notifies.AddRange( ReadNotifies( export, properties ) );
		return montage;
	}

	/// <summary>
	/// What a montage or a sequence sets off, in the order it does.
	/// </summary>
	public static List<Notify> ReadNotifies( UnrealExport export, UnrealProperties properties = null )
	{
		var notifies = new List<Notify>();
		foreach ( var item in (properties ?? export.Properties()).Array( "Notifies" ) )
		{
			if ( item is not UnrealProperties notify ) continue;
			var made = notify.Object( "Notify" );
			if ( made.IsNull ) made = notify.Object( "NotifyStateClass" );
			UnrealExport target = null;
			try
			{
				target = made.IsNull ? null : export.Content.Resolve( made );
			}
			catch ( Exception )
			{
			}
			notifies.Add( new Notify( notify.String( "NotifyName" ) ?? "", notify.Float( "LinkValue" ), notify.Float( "Duration" ), target?.Class ?? "", target is null ? new UnrealProperties() : export.Content.Inherited( target ) ) );
		}
		notifies.Sort( ( a, b ) => a.Time.CompareTo( b.Time ) );
		return notifies;
	}
}
