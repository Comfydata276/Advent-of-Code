using System;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Microsoft.Win32.SafeHandles;

class Day7
{
    static unsafe void Main()
    {
        Run(true);
        Run(false);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static unsafe void Run(bool warmup)
    {
        // Timestamp 0: Start
        long t0 = Stopwatch.GetTimestamp();

        // === FILE READ ===
        using SafeFileHandle handle = File.OpenHandle("input.txt", FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);
        int fileLength = (int)RandomAccess.GetLength(handle);
        
        byte* bufferPtr = stackalloc byte[fileLength];
        Span<byte> bufferSpan = new Span<byte>(bufferPtr, fileLength);
        RandomAccess.Read(handle, bufferSpan, 0);

        // === PARSING ===
        int width = bufferSpan.IndexOf((byte)'\n');
        int lineStride = width + 1;
        if (width > 0 && bufferPtr[width - 1] == '\r') width--;
        else if (width < fileLength && bufferPtr[width + 1] == '\r') lineStride++;

        int height = (fileLength + lineStride - 1) / lineStride;
        int wordCount = (width + 63) >> 6; 
        int totalWords = height * wordCount;

        ulong* splitterMap = stackalloc ulong[totalWords];
        new Span<ulong>(splitterMap, totalWords).Clear();

        uint* splitterMapAsUInt = (uint*)splitterMap;
        int uintStride = wordCount * 2;
        int startCol = -1;
        
        Vector256<byte> vSplitter = Vector256.Create((byte)'^');
        Vector256<byte> vStart = Vector256.Create((byte)'S');

        byte* rowPtr = bufferPtr;

        for (int r = 0; r < height; r++)
        {
            int c = 0;
            int uintOffset = r * uintStride;

            if (Avx2.IsSupported && width >= 32)
            {
                for (; c <= width - 32; c += 32)
                {
                    Vector256<byte> vData = Avx2.LoadVector256(rowPtr + c);
                    uint mask = (uint)Avx2.MoveMask(Avx2.CompareEqual(vData, vSplitter));
                    
                    if (mask != 0) splitterMapAsUInt[uintOffset + (c >> 5)] = mask;

                    int startMask = Avx2.MoveMask(Avx2.CompareEqual(vData, vStart));
                    if (startMask != 0) startCol = c + BitOperations.TrailingZeroCount(startMask);
                }
            }

            for (; c < width; c++)
            {
                byte b = rowPtr[c];
                if (b == '^') splitterMap[r * wordCount + (c >> 6)] |= 1UL << (c & 63);
                else if (b == 'S') startCol = c;
            }
            rowPtr += lineStride;
        }

        // Timestamp 1: Parse Complete
        long t1 = Stopwatch.GetTimestamp();

        // === PART 1: BITWISE SIMULATION ===
        
        ulong* p1_current = stackalloc ulong[wordCount];
        ulong* p1_next = stackalloc ulong[wordCount];
        new Span<ulong>(p1_current, wordCount).Clear();

        if (startCol != -1) p1_current[startCol >> 6] |= 1UL << (startCol & 63);

        long p1_splitCount = 0;
        int lastWordIdx = wordCount - 1;
        ulong lastWordMask = (width & 63) == 0 ? ulong.MaxValue : (1UL << (width & 63)) - 1;

        for (int r = 0; r < height; r++)
        {
            int rowOffset = r * wordCount;
            
            for (int w = 0; w < wordCount; w++)
            {
                ulong beams = p1_current[w];
                if (beams == 0) { p1_next[w] = 0; continue; }

                ulong splitters = splitterMap[rowOffset + w];
                ulong hitSplitter = beams & splitters;
                
                p1_next[w] = (beams & ~splitters) | (hitSplitter << 1) | (hitSplitter >> 1);
                if (hitSplitter != 0) p1_splitCount += BitOperations.PopCount(hitSplitter);
            }

            if (wordCount > 1)
            {
                for (int w = 0; w < wordCount; w++)
                {
                    ulong hitSplitter = p1_current[w] & splitterMap[rowOffset + w];
                    if (hitSplitter == 0) continue;
                    if ((hitSplitter & 0x8000000000000000UL) != 0 && w < lastWordIdx) p1_next[w + 1] |= 1UL;
                    if ((hitSplitter & 1UL) != 0 && w > 0) p1_next[w - 1] |= 0x8000000000000000UL;
                }
            }

            p1_next[lastWordIdx] &= lastWordMask;
            ulong* temp = p1_current; p1_current = p1_next; p1_next = temp;
        }

        // Timestamp 2: Part 1 Complete
        long t2 = Stopwatch.GetTimestamp();

        // === PART 2: COUNTING SIMULATION ===
        
        ulong* p2_current = stackalloc ulong[width];
        ulong* p2_next = stackalloc ulong[width];
        
        new Span<ulong>(p2_current, width).Clear();
        if (startCol != -1) p2_current[startCol] = 1;

        ulong p2_totalExited = 0;

        for (int r = 0; r < height; r++)
        {
            new Span<ulong>(p2_next, width).Clear();
            int rowMapOffset = r * wordCount;

            for (int w = 0; w < wordCount; w++)
            {
                ulong splitters = splitterMap[rowMapOffset + w];
                if (splitters == 0 && (p1_current == null || p2_current[w<<6] == 0)) 
                {
                    // Tiny optimization: if no splitters in this word, 
                    // we can't optimize much without checking if beams exist (which is slow to check all ulongs).
                    // We stick to the inner loop as it's robust.
                }

                int baseCol = w << 6; 
                int limit = (w == lastWordIdx) ? (width - baseCol) : 64;

                for (int bit = 0; bit < limit; bit++)
                {
                    int c = baseCol + bit;
                    ulong count = p2_current[c];
                    
                    if (count == 0) continue;

                    if ((splitters & (1UL << bit)) != 0)
                    {
                        if (c > 0) p2_next[c - 1] += count;
                        else p2_totalExited += count;

                        if (c < width - 1) p2_next[c + 1] += count;
                        else p2_totalExited += count;
                    }
                    else
                    {
                        p2_next[c] += count;
                    }
                }
            }

            ulong* temp = p2_current; p2_current = p2_next; p2_next = temp;
        }

        for (int i = 0; i < width; i++)
        {
            p2_totalExited += p2_current[i];
        }

        // Timestamp 3: Part 2 Complete
        long t3 = Stopwatch.GetTimestamp();

        if (!warmup)
        {
            // Convert Ticks to Microseconds
            double ToMicro(long ticks) => (double)ticks * 1_000_000 / Stopwatch.Frequency;

            Console.WriteLine($"Part 1: {p1_splitCount}");
            Console.WriteLine($"Part 2: {p2_totalExited}");
            Console.WriteLine();
            Console.WriteLine($"Setup/Parse: {ToMicro(t1 - t0),10:F2}μs");
            Console.WriteLine($"Part 1:      {ToMicro(t2 - t1),10:F2}μs");
            Console.WriteLine($"Part 2:      {ToMicro(t3 - t2),10:F2}μs");
            Console.WriteLine($"-----------------------");
            Console.WriteLine($"Total:       {ToMicro(t3 - t0),10:F2}μs");
        }
    }
}