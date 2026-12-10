using System;
using System.Buffers.Binary;
using System.IO;
using Sandbox;
using System.Runtime.CompilerServices;
using System.Text;

namespace UnrealEngine4.Formats;

/// <summary>
/// Reads Unreal's little-endian values from a block of memory, resolving names and object
/// references through the package the block belongs to.
/// </summary>
internal sealed class UnrealReader( byte[] data, UnrealPackage package = null )
{
	public int Position;

	public UnrealPackage Package => package;
	public int Length => data.Length;

	public ReadOnlySpan<byte> ReadSpan( int count )
	{
		if ( count < 0 || count > data.Length - Position ) throw new EndOfStreamException();
		var span = data.AsSpan( Position, count );
		Position += count;
		return span;
	}

	public void Skip( int count ) => ReadSpan( count );

	public byte ReadByte() => ReadSpan( 1 )[0];
	public short ReadInt16() => BinaryPrimitives.ReadInt16LittleEndian( ReadSpan( 2 ) );
	public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian( ReadSpan( 2 ) );
	public int ReadInt32() => BinaryPrimitives.ReadInt32LittleEndian( ReadSpan( 4 ) );
	public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian( ReadSpan( 4 ) );
	public long ReadInt64() => BinaryPrimitives.ReadInt64LittleEndian( ReadSpan( 8 ) );
	public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian( ReadSpan( 4 ) );
	public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian( ReadSpan( 8 ) );

	/// <summary>
	/// Unreal stores a boolean outside a property tag as four bytes.
	/// </summary>
	public bool ReadBool32() => ReadInt32() != 0;

	public T[] ReadArray<T>( int count ) where T : unmanaged
	{
		var values = new T[count];
		using var reader = ByteStream.CreateReader( ReadSpan( checked(count * Unsafe.SizeOf<T>()) ) );
		for ( int i = 0; i < count; i++ ) values[i] = reader.Read<T>();
		return values;
	}

	/// <summary>
	/// A bulk array: the size of one element, then the count, then the elements.
	/// </summary>
	public T[] ReadBulkArray<T>() where T : unmanaged
	{
		int stride = ReadInt32();
		int count = ReadInt32();
		if ( stride != Unsafe.SizeOf<T>() && count != 0 ) throw new InvalidDataException( $"Expected {Unsafe.SizeOf<T>()}-byte elements, found {stride}." );
		return ReadArray<T>( count );
	}

	/// <summary>
	/// A length-prefixed string: a negative length marks UTF-16, and the terminator is counted.
	/// </summary>
	public string ReadString()
	{
		int length = ReadInt32();
		if ( length == 0 ) return "";
		if ( length < 0 ) return Encoding.Unicode.GetString( ReadSpan( -length * 2 )[..^2] );
		return Encoding.Latin1.GetString( ReadSpan( length )[..^1] );
	}

	/// <summary>
	/// A name from the package's table; a number above zero is a suffix one lower.
	/// </summary>
	public string ReadName()
	{
		int index = ReadInt32();
		int number = ReadInt32();
		var name = package.Names[index];
		return number == 0 ? name : $"{name}_{number - 1}";
	}

	/// <summary>
	/// A reference to another object: an export of this package, an import from another, or nothing.
	/// </summary>
	public UnrealObject ReadObject() => new( package, ReadInt32() );
}

/// <summary>
/// A reference held by a package: above zero an export, below zero an import, zero nothing.
/// </summary>
internal readonly record struct UnrealObject( UnrealPackage Package, int Index )
{
	public bool IsNull => Index == 0 || Package is null;

	/// <summary>
	/// The object's name alone.
	/// </summary>
	public string Name => IsNull ? null : Package.ObjectName( Index );

	/// <summary>
	/// The object's full path, such as /Game/Meshes/Rock.Rock.
	/// </summary>
	public string Path => IsNull ? null : Package.ObjectPath( Index );

	/// <summary>
	/// The package the object lives in, such as /Game/Meshes/Rock.
	/// </summary>
	public string PackageName => IsNull ? null : Package.ObjectPackage( Index );

	public override string ToString() => Path ?? "None";
}
