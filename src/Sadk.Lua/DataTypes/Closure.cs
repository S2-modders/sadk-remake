using System;
using System.Collections.Generic;
using MoonSharp.Interpreter.Execution;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// A class representing a script function
	/// </summary>
	public class Closure : RefIdObject, IScriptPrivateResource
	{


		/// <summary>
		/// Gets the entry point location in bytecode .
		/// </summary>
		public int EntryPointByteCodeLocation { get; private set; }


		/// <summary>
		/// Gets the script owning this function
		/// </summary>
		public Script OwnerScript { get; private set; }


		/// <summary>
		/// Shortcut for an empty closure
		/// </summary>
		private static ClosureContext emptyClosure = new ClosureContext();

		/// <summary>
		/// The current closure context
		/// </summary>
		internal ClosureContext ClosureContext { get; private set; }


		/// <summary>
		/// Initializes a new instance of the <see cref="Closure"/> class.
		/// </summary>
		/// <param name="script">The script.</param>
		/// <param name="idx">The index.</param>
		/// <param name="symbols">The symbols.</param>
		/// <param name="resolvedLocals">The cells of the captured locals.</param>
		internal Closure(Script script, int idx, SymbolRef[] symbols, UpvalueCell[] resolvedLocals)
		{
			OwnerScript = script;

			EntryPointByteCodeLocation = idx;

			if (symbols.Length > 0)
				ClosureContext = new ClosureContext(symbols, resolvedLocals);
			else
				ClosureContext = emptyClosure;
		}

		/// <summary>
		/// Calls this function with the specified args
		/// </summary>
		/// <returns></returns>
		/// <exception cref="System.ArgumentException">Thrown if function is not of DataType.Function</exception>
		public DynValue Call()
		{
			return OwnerScript.Call(DynValue.NewClosure(this));
		}

		/// <summary>
		/// Calls this function with the specified args
		/// </summary>
		/// <param name="args">The arguments to pass to the function.</param>
		/// <returns></returns>
		/// <exception cref="System.ArgumentException">Thrown if function is not of DataType.Function</exception>
		public DynValue Call(params object[] args)
		{
			return OwnerScript.Call(DynValue.NewClosure(this), args);
		}

		/// <summary>
		/// Calls this function with the specified args
		/// </summary>
		/// <param name="args">The arguments to pass to the function.</param>
		/// <returns></returns>
		/// <exception cref="System.ArgumentException">Thrown if function is not of DataType.Function</exception>
		public DynValue Call(params DynValue[] args)
		{
			return OwnerScript.Call(DynValue.NewClosure(this), args);
		}


		/// <summary>
		/// Gets the number of upvalues in this closure
		/// </summary>
		/// <returns>The number of upvalues in this closure</returns>
		public int GetUpvaluesCount()
		{
			return ClosureContext.Count;
		}

		/// <summary>
		/// Gets the name of the specified upvalue.
		/// </summary>
		/// <param name="idx">The index of the upvalue.</param>
		/// <returns>The upvalue name</returns>
		public string GetUpvalueName(int idx)
		{
			return ClosureContext.Symbols[idx];
		}

		/// <summary>
		/// Gets the value of an upvalue. To set the value, use SetUpvalue (Sadk.Lua fork: values never change).
		/// </summary>
		/// <param name="idx">The index of the upvalue.</param>
		/// <returns>The value of an upvalue </returns>
		public DynValue GetUpvalue(int idx)
		{
			return ClosureContext.Cells[idx].Value;
		}

		/// <summary>
		/// Sadk.Lua fork: assigns an upvalue, for this closure and every other one that captured the same variable.
		/// </summary>
		/// <param name="idx">The index of the upvalue.</param>
		/// <param name="value">The value it gets.</param>
		public void SetUpvalue(int idx, DynValue value)
		{
			ClosureContext.Cells[idx].Value = value;
		}

		/// <summary>
		/// Sadk.Lua fork: gives this closure a cell of its own for upvalue <paramref name="idx"/>, holding
		/// <paramref name="value"/>; other closures that shared the old cell keep it. Closures this one creates later
		/// capture the new cell. Used for Lua 5.0's <c>setfenv(f, t)</c> on the <c>_ENV</c> upvalue: in 5.0 the
		/// environment belongs to the function, while MoonSharp's functions of one chunk share one <c>_ENV</c> cell.
		/// </summary>
		public void DetachUpvalue(int idx, DynValue value)
		{
			if (ReferenceEquals(ClosureContext, emptyClosure))
				throw new ArgumentOutOfRangeException("idx");
			ClosureContext.Cells[idx] = new UpvalueCell(value);
		}


	}
}
