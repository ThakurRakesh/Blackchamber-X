# Object-Oriented Programming (OOP)

This file gives the four OOP principles and how to use them in this code.

## 1. Encapsulation

Encapsulation keeps data and the methods that change it in one class.
Other code changes the data only through these methods.

1. Make fields `private`.
2. Give public access only through methods or properties.
3. Validate the value in the method that changes it.

```csharp
public sealed class Wallet
{
    private decimal _balance;

    public decimal Balance => _balance;

    public void Deposit(decimal amount)
    {
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount));
        _balance += amount;
    }
}
```

## 2. Abstraction

Abstraction shows what an object does. It hides how the object does it.

1. Define an interface for each external service.
2. Let the caller use the interface, not the concrete class.

```csharp
public interface IFileStore
{
    Task SaveAsync(string path, Stream data, CancellationToken ct);
}
```

## 3. Inheritance

Inheritance lets a class use the members of a base class.

1. Use inheritance only for a true "is a" relation.
2. Keep the hierarchy short. Use a maximum of two levels.
3. Use composition when you are not sure.
4. Mark a class `sealed` if no class must inherit from it.

## 4. Polymorphism

Polymorphism lets one call do different things for different types.

```csharp
public abstract class Shape { public abstract double Area(); }
public sealed class Circle(double r) : Shape { public override double Area() => Math.PI * r * r; }
public sealed class Square(double s) : Shape { public override double Area() => s * s; }
```

## Composition over inheritance

Composition puts one object inside another object.
It is easier to change and to test than inheritance.

```csharp
public sealed class ReportService(IFileStore store, IPdfWriter writer) { }
```

## Checklist

1. Each class has one clear responsibility.
2. Fields are private.
3. Callers use interfaces.
4. The inheritance hierarchy has a maximum of two levels.
