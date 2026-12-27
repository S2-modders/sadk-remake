using System;

namespace MoonSharp.Interpreter.Execution.VM
{
	/// <summary>
	/// Sadk.Lua fork: the running calls of a processor. A frame is made once per depth and used again by the next call at
	/// that depth (FORK.md 8); upstream made a new one for every call.
	/// </summary>
	internal sealed class CallStack
	{
		// as deep as upstream's stack was; a call beyond it fails as it did there
		private const int MaxDepth = 131072;

		// frames deeper than this are not kept, so that one runaway recursion does not hold memory for the rest of a match
		private const int KeptFrames = 1024;

		private CallStackItem[] m_Frames = new CallStackItem[32];
		private int m_Count;

		public int Count { get { return m_Count; } }

		public CallStackItem Peek(int offset = 0)
		{
			return m_Frames[m_Count - 1 - offset];
		}

		/// <summary>
		/// The frame of a new call on top of the stack; the caller describes the call in it. A popped frame is valid only
		/// until the next push.
		/// </summary>
		public CallStackItem Push()
		{
			if (m_Count == m_Frames.Length)
			{
				if (m_Count >= MaxDepth)
					throw new IndexOutOfRangeException("The Lua call stack is full.");
				Array.Resize(ref m_Frames, m_Count * 2);
			}

			CallStackItem frame = m_Frames[m_Count] ?? (m_Frames[m_Count] = new CallStackItem());
			++m_Count;
			frame.Begin();
			return frame;
		}

		public CallStackItem Pop()
		{
			CallStackItem frame = m_Frames[--m_Count];
			if (m_Count >= KeptFrames)
				m_Frames[m_Count] = null;
			frame.End();
			return frame;
		}
	}
}
