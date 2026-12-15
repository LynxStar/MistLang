using Standard;

namespace Snippet;

internal class Animal
{
    public string Species;

    public Animal(string species)
    {
        this.Species = "";
        this.Species = species;
    }

    public string GetSpecies()
    {
        return this.Species;
    }
}

internal class AnimalHandler<T>
    where T : Animal
{
    [System.Diagnostics.CodeAnalysis.AllowNull]
    public T Animal;

    public AnimalHandler(T animal)
    {
        MistǀReceiver<T>.Rebind(ref this.Animal, animal);
    }

    public string GetSpeciesName()
    {
        return this.Animal.GetSpecies();
    }
}
