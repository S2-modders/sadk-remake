using System;
using System.Reflection;
using MoonSharp.Interpreter.CoreLib;

namespace MoonSharp.Interpreter
{
	/// <summary>
	/// Class managing modules (mostly as extension methods)
	/// </summary>
	public static class ModuleRegister
	{
		/// <summary>
		/// Register the core modules to a table
		/// </summary>
		/// <param name="table">The table.</param>
		/// <param name="modules">The modules.</param>
		/// <returns></returns>
		public static Table RegisterCoreModules(this Table table, CoreModules modules)
		{
			if (modules.Has(CoreModules.GlobalConsts)) RegisterConstants(table);
			if (modules.Has(CoreModules.TableIterators)) RegisterModuleType<TableIteratorsModule>(table);
			if (modules.Has(CoreModules.Basic)) RegisterModuleType<BasicModule>(table);
			if (modules.Has(CoreModules.Metatables)) RegisterModuleType<MetaTableModule>(table);
			if (modules.Has(CoreModules.String)) RegisterModuleType<StringModule>(table);
			if (modules.Has(CoreModules.Table)) RegisterModuleType<TableModule>(table);
			if (modules.Has(CoreModules.Table)) RegisterModuleType<TableModule_Globals>(table);
			if (modules.Has(CoreModules.ErrorHandling)) RegisterModuleType<ErrorHandlingModule>(table);
			if (modules.Has(CoreModules.Math)) RegisterModuleType<MathModule>(table);
			if (modules.Has(CoreModules.Coroutine)) RegisterModuleType<CoroutineModule>(table);

			return table;
		}



		/// <summary>
		/// Registers the standard constants (_G, _VERSION) to a table
		/// </summary>
		/// <param name="table">The table.</param>
		/// <returns></returns>
		public static Table RegisterConstants(this Table table)
		{
			table.Set("_G", DynValue.NewTable(table));
			table.Set("_VERSION", DynValue.NewString(string.Format("MoonSharp {0}", Script.VERSION)));

			return table;
		}



		/// <summary>
		/// Registers a module type to the specified table
		/// </summary>
		/// <param name="gtable">The table.</param>
		/// <param name="t">The type</param>
		/// <returns></returns>
		/// <exception cref="System.ArgumentException">If the module contains some incompatibility</exception>
		public static Table RegisterModuleType(this Table gtable, Type t)
		{
			const BindingFlags members = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
			Table table = CreateModuleNamespace(gtable, t);

			foreach (MethodInfo mi in t.GetMethods(members))
			{
				MoonSharpModuleMethodAttribute attr = mi.GetCustomAttribute<MoonSharpModuleMethodAttribute>(false);
				if (attr != null)
				{
					string name = (!string.IsNullOrEmpty(attr.Name)) ? attr.Name : mi.Name;
					table.Set(name, DynValue.NewCallback(mi.CreateDelegate<Func<ScriptExecutionContext, CallbackArguments, DynValue>>(), name));
				}
				else if (mi.Name == "MoonSharpInit")
				{
					mi.Invoke(null, new object[] { gtable, table });
				}
			}

			foreach (FieldInfo fi in t.GetFields(members))
			{
				if (fi.IsDefined(typeof(MoonSharpModuleConstantAttribute), false))
					table.Set(fi.Name, DynValue.FromObject(fi.GetValue(null)));
			}

			return gtable;
		}

		private static Table CreateModuleNamespace(Table gtable, Type t)
		{
			MoonSharpModuleAttribute attr = t.GetCustomAttribute<MoonSharpModuleAttribute>(false);

			if (string.IsNullOrEmpty(attr.Namespace))
			{
				return gtable;
			}
			else
			{
				Table table = null;

				DynValue found = gtable.Get(attr.Namespace);

				if (found.Type == DataType.Table)
				{
					table = found.Table;
				}
				else
				{
					table = new Table(gtable.OwnerScript);
					gtable.Set(attr.Namespace, DynValue.NewTable(table));
				}

				return table;
			}
		}

		/// <summary>
		/// Registers a module type to the specified table
		/// </summary>
		/// <typeparam name="T">The module type</typeparam>
		/// <param name="table">The table.</param>
		/// <returns></returns>
		/// <exception cref="System.ArgumentException">If the module contains some incompatibility</exception>
		public static Table RegisterModuleType<T>(this Table table)
		{
			return RegisterModuleType(table, typeof(T));
		}


	}
}
