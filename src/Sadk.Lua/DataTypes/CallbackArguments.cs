using System.Collections.Generic;
using MoonSharp.Interpreter.DataStructs;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// This class is a container for arguments received by a CallbackFunction
	/// </summary>
	public class CallbackArguments
	{
		IList<DynValue> m_Args;
		int m_Count;
		bool m_LastIsTuple = false;

		/// <summary>
		/// Initializes a new instance of the <see cref="CallbackArguments" /> class.
		/// </summary>
		/// <param name="args">The arguments.</param>
		public CallbackArguments(IList<DynValue> args)
		{
			Set(args);
		}

		/// <summary>
		/// Sadk.Lua fork: a list a call frame uses for one call after the other (<see cref="Set"/>, <see cref="Release"/>;
		/// FORK.md 8).
		/// </summary>
		internal CallbackArguments()
		{
		}

		/// <summary>
		/// Sadk.Lua fork: the end of the call; reading the list afterwards fails instead of giving another call's values.
		/// </summary>
		internal void Release()
		{
			m_Args = null;
		}

		internal void Set(IList<DynValue> args)
		{
			m_Args = args;
			m_LastIsTuple = false;

			if (m_Args.Count > 0)
			{
				var last = m_Args[m_Args.Count - 1];

				if (last.Type == DataType.Tuple)
				{
					m_Count = last.Tuple.Length - 1 + m_Args.Count;
					m_LastIsTuple = true;
				}
				else if (last.Type == DataType.Void)
				{
					m_Count = m_Args.Count - 1;
				}
				else
				{
					m_Count = m_Args.Count;
				}
			}
			else
			{
				m_Count = 0;
			}
		}

		/// <summary>
		/// Gets the count of arguments
		/// </summary>
		public int Count
		{
			get { return m_Count; }
		}


		/// <summary>
		/// Gets the <see cref="DynValue"/> at the specified index, or Void if not found 
		/// </summary>
		public DynValue this[int index]
		{
			get
			{
				return RawGet(index, true) ?? DynValue.Void;
			}
		}

		/// <summary>
		/// Gets the <see cref="DynValue" /> at the specified index, or null.
		/// </summary>
		/// <param name="index">The index.</param>
		/// <param name="translateVoids">if set to <c>true</c> all voids are translated to nils.</param>
		/// <returns></returns>
		public DynValue RawGet(int index, bool translateVoids)
		{
			DynValue v;

			if (index >= m_Count)
				return null;

			if (!m_LastIsTuple || index < m_Args.Count - 1)
				v = m_Args[index];
			else
				v = m_Args[m_Args.Count - 1].Tuple[index - (m_Args.Count - 1)];

			if (v.Type == DataType.Tuple)
			{
				if (v.Tuple.Length > 0)
					v = v.Tuple[0];
				else
					v = DynValue.Nil;
			}

			if (translateVoids && v.Type == DataType.Void)
			{
				v = DynValue.Nil;
			}

			return v;
		}


		/// <summary>
		/// Converts the arguments to an array
		/// </summary>
		/// <param name="skip">The number of elements to skip (default= 0).</param>
		/// <returns></returns>
		public DynValue[] GetArray(int skip = 0)
		{
			if (skip >= m_Count)
				return System.Array.Empty<DynValue>();

			DynValue[] vals = new DynValue[m_Count - skip];

			for (int i = skip; i < m_Count; i++)
				vals[i - skip] = this[i];

			return vals;
		}

		/// <summary>
		/// Gets the specified argument as as an argument of the specified type. If not possible,
		/// an exception is raised.
		/// </summary>
		/// <param name="argNum">The argument number.</param>
		/// <param name="funcName">Name of the function.</param>
		/// <param name="type">The type desired.</param>
		/// <param name="allowNil">if set to <c>true</c> nil values are allowed.</param>
		/// <returns></returns>
		public DynValue AsType(int argNum, string funcName, DataType type, bool allowNil = false)
		{
			return this[argNum].CheckType(funcName, type, argNum, allowNil ? TypeValidationFlags.AllowNil | TypeValidationFlags.AutoConvert : TypeValidationFlags.AutoConvert);
		}


		/// <summary>
		/// Gets the specified argument as a string, calling the __tostring metamethod if needed, in a NON
		/// yield-compatible way.
		/// </summary>
		/// <param name="executionContext">The execution context.</param>
		/// <param name="argNum">The argument number.</param>
		/// <param name="funcName">Name of the function.</param>
		/// <returns></returns>
		/// <exception cref="ScriptRuntimeException">'tostring' must return a string to '{0}'</exception>
		public string AsStringUsingMeta(ScriptExecutionContext executionContext, int argNum, string funcName)
		{
			if ((this[argNum].Type == DataType.Table) && (this[argNum].Table.MetaTable != null) &&
				(this[argNum].Table.MetaTable.RawGet("__tostring") != null))
			{
				var v = executionContext.GetScript().Call(this[argNum].Table.MetaTable.RawGet("__tostring"), this[argNum]);

				if (v.Type != DataType.String)
					throw new ScriptRuntimeException("'tostring' must return a string to '{0}'", funcName);

				return v.ToPrintString();
			}
			else
			{
				return (this[argNum].ToPrintString(executionContext.GetScript()));	// Sadk.Lua fork: per-script numbers
			}
		}


	}
}
