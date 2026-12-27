using System;
using System.Collections.Generic;
using MoonSharp.Interpreter.DataStructs;
using MoonSharp.Interpreter.Debugging;

namespace MoonSharp.Interpreter.Execution.VM
{
	/// <summary>
	/// A call that runs. Sadk.Lua fork: the frames of a processor are reused (<see cref="CallStack"/>), with their locals
	/// and with the argument list and the context a CLR function gets (FORK.md 8).
	/// </summary>
	internal sealed class CallStackItem
	{
		public int Debug_EntryPoint;
		public SymbolRef[] Debug_Symbols;

		public SourceRef CallingSourceRef;

		public CallbackFunction ClrFunction;
		public CallbackFunction Continuation;
		public CallbackFunction ErrorHandler;
		public DynValue ErrorHandlerBeforeUnwind;

		public int BasePointer;
		public int ReturnAddress;
		public ClosureContext ClosureScope;

		public CallStackItemFlags Flags;

		// The locals of a script function. A local a closure captured lives in its cell; most functions have none.
		private DynValue[] m_Locals = Array.Empty<DynValue>();
		private UpvalueCell[] m_Cells;
		private int m_LocalCount;

		private Slice<DynValue> m_Slice;
		private CallbackArguments m_ClrArguments;
		private ScriptExecutionContext m_ClrContext;

		/// <summary>
		/// The number of locals; 0 for a CLR function and before the function's first instruction.
		/// </summary>
		public int LocalCount { get { return m_LocalCount; } }

		public void BeginLocals(int count)
		{
			if (m_Locals.Length < count)
				m_Locals = new DynValue[count];
			m_LocalCount = count;
		}

		/// <summary>
		/// The value of a local; null while nothing was assigned to it.
		/// </summary>
		public DynValue GetLocal(int index)
		{
			if (m_Cells != null && m_Cells[index] != null)
				return m_Cells[index].Value;
			return m_Locals[index];
		}

		public void SetLocal(int index, DynValue value)
		{
			if (m_Cells != null && m_Cells[index] != null)
				m_Cells[index].Value = value;
			else
				m_Locals[index] = value;
		}

		/// <summary>
		/// The cell of a local for a closure that captures it, made at the first capture.
		/// </summary>
		public UpvalueCell CaptureLocal(int index)
		{
			if (m_Cells == null)
				m_Cells = new UpvalueCell[m_LocalCount];
			return m_Cells[index] ?? (m_Cells[index] = new UpvalueCell(m_Locals[index]));
		}

		/// <summary>
		/// The end of a block: its locals have no value, and the next run of the block makes cells of its own.
		/// </summary>
		public void ClearLocals(int from, int to)
		{
			Array.Clear(m_Locals, from, to - from + 1);
			if (m_Cells != null)
				Array.Clear(m_Cells, from, to - from + 1);
		}

		/// <summary>
		/// <paramref name="count"/> values of the stack as a list, valid during the call.
		/// </summary>
		public IList<DynValue> StackSlice(FastStack<DynValue> stack, int from, int count)
		{
			if (m_Slice == null)
				m_Slice = new Slice<DynValue>(stack, from, count, false);
			else
				m_Slice.Set(stack, from, count);
			return m_Slice;
		}

		/// <summary>
		/// The argument list a CLR function gets, valid during the call.
		/// </summary>
		public CallbackArguments ClrArguments(IList<DynValue> args, bool isMethodCall)
		{
			if (m_ClrArguments == null)
				m_ClrArguments = new CallbackArguments();
			m_ClrArguments.Set(args, isMethodCall);
			return m_ClrArguments;
		}

		/// <summary>
		/// The context a CLR function gets, valid during the call.
		/// </summary>
		public ScriptExecutionContext ClrContext(Processor processor, CallbackFunction function, SourceRef calledFrom)
		{
			if (m_ClrContext == null)
				m_ClrContext = new ScriptExecutionContext(processor, function, calledFrom);
			else
				m_ClrContext.Reuse(function, calledFrom);
			return m_ClrContext;
		}

		/// <summary>
		/// A new call: nothing is left of the frame's last one.
		/// </summary>
		public void Begin()
		{
			Debug_EntryPoint = 0;
			CallingSourceRef = null;
			ClrFunction = null;
			Continuation = null;
			ErrorHandler = null;
			ErrorHandlerBeforeUnwind = null;
			BasePointer = 0;
			ReturnAddress = 0;
			Flags = CallStackItemFlags.None;
		}

		/// <summary>
		/// The call is over: the frame keeps none of its values. What the caller of a pop still reads (the return
		/// address, the handlers, the flags) stays until the frame is used again.
		/// </summary>
		public void End()
		{
			if (m_LocalCount > 0)
			{
				Array.Clear(m_Locals, 0, m_LocalCount);
				m_LocalCount = 0;
				m_Cells = null;
			}
			ClosureScope = null;
			Debug_Symbols = null;
			if (m_ClrArguments != null)
				m_ClrArguments.Release();
		}
	}

}
