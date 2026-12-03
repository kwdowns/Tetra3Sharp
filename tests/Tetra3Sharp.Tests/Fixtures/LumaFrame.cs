using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace Tetra3Sharp.Tests.Fixtures;

/// <summary>An 8-bit grey frame decoded from a rendered PNG: row-major luma, stride = width.</summary>
internal sealed record LumaFrame(string Name, int Width, int Height, byte[] Pixels);
