using System.Linq.Expressions;
using System.Reflection;

namespace ArchoStorage.Integration
{
  /// <summary>
  /// Compiles discovered soft-dependency <see cref="MethodInfo"/> handles once at startup
  /// into strongly-typed delegates so runtime sidearm checks and equips incur zero
  /// reflection invocation, parameter-array allocation, or boxing overhead.
  /// </summary>
  public static class SidearmDelegateCompiler
  {
    /// <summary>
    /// Compiles a static sidearm equip method accepting (pawn, weapon[, bool[, bool]])
    /// into a reusable <see cref="Action{TPawn, TWeapon}"/> delegate.
    /// </summary>
    public static Action<TPawn, TWeapon>? TryCompileEquipWeapon<TPawn, TWeapon>(MethodInfo? method)
    {
      if (!TryBuildEquipWeaponCall<TPawn, TWeapon>(
        method,
        out ParameterExpression? pawnParam,
        out ParameterExpression? weaponParam,
        out MethodCallExpression? call))
      {
        return null;
      }

      try
      {
        return Expression.Lambda<Action<TPawn, TWeapon>>(call!, pawnParam!, weaponParam!).Compile();
      }
      catch
      {
        return null;
      }
    }

    /// <summary>
    /// Compiles a static sidearm equip method accepting (pawn, weapon[, bool[, bool]])
    /// into a reusable <see cref="Func{TPawn, TWeapon, Boolean}"/> delegate that preserves
    /// a <see cref="bool"/> return value (or returns <c>true</c> for <c>void</c>/other return types).
    /// </summary>
    public static Func<TPawn, TWeapon, bool>? TryCompileEquipWeaponFunc<TPawn, TWeapon>(MethodInfo? method)
    {
      if (!TryBuildEquipWeaponCall<TPawn, TWeapon>(
        method,
        out ParameterExpression? pawnParam,
        out ParameterExpression? weaponParam,
        out MethodCallExpression? call))
      {
        return null;
      }

      try
      {
        Expression body = method!.ReturnType == typeof(bool)
          ? call!
          : Expression.Block(call!, Expression.Constant(true));
        return Expression.Lambda<Func<TPawn, TWeapon, bool>>(body, pawnParam!, weaponParam!).Compile();
      }
      catch
      {
        return null;
      }
    }

    private static bool TryBuildEquipWeaponCall<TPawn, TWeapon>(
      MethodInfo? method,
      out ParameterExpression? pawnParam,
      out ParameterExpression? weaponParam,
      out MethodCallExpression? call)
    {
      pawnParam = null;
      weaponParam = null;
      call = null;

      if (method == null || !method.IsStatic)
      {
        return false;
      }

      ParameterInfo[] ps = method.GetParameters();
      if (ps.Length is < 2 or > 4)
      {
        return false;
      }

      if (!ps[0].ParameterType.IsAssignableFrom(typeof(TPawn))
        || !ps[1].ParameterType.IsAssignableFrom(typeof(TWeapon)))
      {
        return false;
      }

      for (int i = 2; i < ps.Length; i++)
      {
        if (ps[i].ParameterType != typeof(bool))
        {
          return false;
        }
      }

      try
      {
        pawnParam = Expression.Parameter(typeof(TPawn), "pawn");
        weaponParam = Expression.Parameter(typeof(TWeapon), "weapon");
        var args = new Expression[ps.Length];
        args[0] = ConvertIfNeeded(pawnParam, ps[0].ParameterType);
        args[1] = ConvertIfNeeded(weaponParam, ps[1].ParameterType);
        if (ps.Length >= 3)
        {
          args[2] = Expression.Constant(false);
        }

        if (ps.Length == 4)
        {
          args[3] = Expression.Constant(true);
        }

        call = Expression.Call(method, args);
        return true;
      }
      catch
      {
        return false;
      }
    }

    /// <summary>
    /// Compiles a static sidearm capability check method accepting either
    /// <c>bool Method(TDef, TPawn, out TReason)</c> or <c>bool Method(TPawn, TWeapon)</c>
    /// into a reusable <see cref="Func{TPawn, TWeapon, Boolean}"/> delegate.
    /// </summary>
    public static Func<TPawn, TWeapon, bool>? TryCompileCanCarry<TPawn, TWeapon, TDef>(
      MethodInfo? method,
      Func<ParameterExpression, Expression> defExpressionFactory)
    {
      if (method == null || !method.IsStatic || method.ReturnType != typeof(bool))
      {
        return null;
      }

      if (defExpressionFactory == null)
      {
        throw new ArgumentNullException(nameof(defExpressionFactory));
      }

      ParameterInfo[] ps = method.GetParameters();

      try
      {
        ParameterExpression pawnParam = Expression.Parameter(typeof(TPawn), "pawn");
        ParameterExpression weaponParam = Expression.Parameter(typeof(TWeapon), "weapon");

        if (ps.Length == 3
          && ps[2].ParameterType.IsByRef
          && ps[0].ParameterType.IsAssignableFrom(typeof(TDef))
          && ps[1].ParameterType.IsAssignableFrom(typeof(TPawn)))
        {
          Type? outElementType = ps[2].ParameterType.GetElementType();
          if (outElementType == null)
          {
            return null;
          }

          ParameterExpression outVar = Expression.Variable(outElementType, "reason");
          Expression defExpr = ConvertIfNeeded(defExpressionFactory(weaponParam), ps[0].ParameterType);
          Expression pawnExpr = ConvertIfNeeded(pawnParam, ps[1].ParameterType);
          MethodCallExpression call = Expression.Call(method, defExpr, pawnExpr, outVar);
          BlockExpression block = Expression.Block(new[] { outVar }, call);
          return Expression.Lambda<Func<TPawn, TWeapon, bool>>(block, pawnParam, weaponParam).Compile();
        }

        if (ps.Length == 2
          && ps[0].ParameterType.IsAssignableFrom(typeof(TPawn))
          && ps[1].ParameterType.IsAssignableFrom(typeof(TWeapon)))
        {
          MethodCallExpression call = Expression.Call(
            method,
            ConvertIfNeeded(pawnParam, ps[0].ParameterType),
            ConvertIfNeeded(weaponParam, ps[1].ParameterType));
          return Expression.Lambda<Func<TPawn, TWeapon, bool>>(call, pawnParam, weaponParam).Compile();
        }
      }
      catch
      {
        return null;
      }

      return null;
    }

    /// <summary>
    /// Compiles the two-step sidearm memory notification
    /// (<c>var comp = getComp(pawn); if (comp != null) comp.InformAdded(weapon);</c>)
    /// into a single reusable <see cref="Action{TPawn, TWeapon}"/> delegate.
    /// </summary>
    public static Action<TPawn, TWeapon>? TryCompileMemoryInform<TPawn, TWeapon>(
      MethodInfo? getCompMethod,
      MethodInfo? informAddedMethod)
    {
      if (getCompMethod == null
        || !getCompMethod.IsStatic
        || informAddedMethod == null
        || informAddedMethod.IsStatic
        || informAddedMethod.DeclaringType == null)
      {
        return null;
      }

      ParameterInfo[] getPs = getCompMethod.GetParameters();
      ParameterInfo[] informPs = informAddedMethod.GetParameters();
      if (getPs.Length != 1
        || informPs.Length != 1
        || !getPs[0].ParameterType.IsAssignableFrom(typeof(TPawn))
        || !informPs[0].ParameterType.IsAssignableFrom(typeof(TWeapon))
        || getCompMethod.ReturnType.IsValueType
        || !informAddedMethod.DeclaringType.IsAssignableFrom(getCompMethod.ReturnType))
      {
        return null;
      }

      try
      {
        ParameterExpression pawnParam = Expression.Parameter(typeof(TPawn), "pawn");
        ParameterExpression weaponParam = Expression.Parameter(typeof(TWeapon), "weapon");
        ParameterExpression compVar = Expression.Variable(getCompMethod.ReturnType, "comp");

        BinaryExpression assignComp = Expression.Assign(
          compVar,
          Expression.Call(getCompMethod, ConvertIfNeeded(pawnParam, getPs[0].ParameterType)));

        MethodCallExpression callInform = Expression.Call(
          ConvertIfNeeded(compVar, informAddedMethod.DeclaringType),
          informAddedMethod,
          ConvertIfNeeded(weaponParam, informPs[0].ParameterType));

        ConditionalExpression guardedCall = Expression.IfThen(
          Expression.NotEqual(compVar, Expression.Constant(null, getCompMethod.ReturnType)),
          callInform);

        BlockExpression body = Expression.Block(new[] { compVar }, assignComp, guardedCall);
        return Expression.Lambda<Action<TPawn, TWeapon>>(body, pawnParam, weaponParam).Compile();
      }
      catch
      {
        return null;
      }
    }

    private static Expression ConvertIfNeeded(Expression expr, Type targetType)
    {
      return expr.Type == targetType ? expr : Expression.Convert(expr, targetType);
    }
  }
}
